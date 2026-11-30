using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Pukar.Shared;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Application.Services.Auth;
using Pukar.Usermanagement.Application.Services.Email;
using Pukar.Usermanagement.Application.Services.Jwt;
using Pukar.Usermanagement.Application.Services.Password;
using Pukar.Usermanagement.Application.Services.SignIn;
using Pukar.Usermanagement.Contracts.Auth;
using Pukar.Usermanagement.Domain.Database;
using Pukar.Usermanagement.Domain.DbModels;
using Pukar.Usermanagement.Domain.Repositories.Interface;
using Pukar.Usermanagement.Infrastructure.Repositories;
using Pukar.Usermanagement.Infrastructure.Services;
using Pukar.Usermanagement.UnitTests.TestSupport;

namespace Pukar.Usermanagement.UnitTests.Application;

[TestFixture]
public sealed class AuthPasswordResetTests
{
    // B13: the token and email are made by the background worker, so this test (B13 U12) now calls the worker
    // method ProcessPasswordResetRequestAsync with the normalised email instead of RequestPasswordResetAsync.
    [Test]
    public async Task ProcessPasswordResetRequestAsync_CreatesHashedTokenAndSendsLink()
    {
        var service = CreateService(out var db, out var email);
        db.Users.Add(new User
        {
            Email = "person@example.com",
            NormalizedEmail = "PERSON@EXAMPLE.COM",
            PasswordHash = "existing-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        await service.ProcessPasswordResetRequestAsync("PERSON@EXAMPLE.COM");

        var token = db.PasswordResetTokens.Single();
        var message = email.Messages.Single();
        var encodedToken = Regex.Match(message.Body, "reset-password\\?token=([^\\\"]+)").Groups[1].Value;
        var rawToken = Uri.UnescapeDataString(encodedToken);

        Assert.That(rawToken, Is.Not.Empty);
        Assert.That(token.TokenHash, Is.EqualTo(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)))));
        Assert.That(message.ToEmail, Is.EqualTo("person@example.com"));
        Assert.That(message.Body, Does.Contain("This link expires in 30 minutes"));
    }

    [Test]
    public async Task ResetPasswordAsync_ChangesPasswordAndRejectsReuse()
    {
        var service = CreateService(out var db, out _);
        var hasher = new BcryptPasswordHasher();
        const string rawToken = "reset-token-value";
        var user = new User
        {
            Email = "person@example.com",
            NormalizedEmail = "PERSON@EXAMPLE.COM",
            PasswordHash = hasher.HashPassword("OldPassword123!"),
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        db.PasswordResetTokens.Add(new PasswordResetToken
        {
            UserId = user.Id,
            TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))),
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(30),
            CreatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        await service.ResetPasswordAsync(new ResetPasswordRequestModel
        {
            Token = rawToken,
            NewPassword = "NewPassword123!",
        });

        var updated = db.Users.Single(x => x.Id == user.Id);
        Assert.That(hasher.VerifyPassword("NewPassword123!", updated.PasswordHash), Is.True);
        Assert.That(db.PasswordResetTokens.Single().UsedAtUtc, Is.Not.Null);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => service.ResetPasswordAsync(new ResetPasswordRequestModel
        {
            Token = rawToken,
            NewPassword = "AnotherPassword123!",
        }));
        Assert.That(ex!.Message, Does.Contain("invalid or expired"));
    }

    [Test]
    public async Task ResetPasswordAsync_EnforcesPasswordPolicy()
    {
        var service = CreateService(out var db, out _);
        var user = new User
        {
            Email = "person@example.com",
            NormalizedEmail = "PERSON@EXAMPLE.COM",
            PasswordHash = "existing-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        const string rawToken = "reset-token-value";
        db.PasswordResetTokens.Add(new PasswordResetToken
        {
            UserId = user.Id,
            TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))),
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(30),
            CreatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => service.ResetPasswordAsync(new ResetPasswordRequestModel
        {
            Token = rawToken,
            NewPassword = "short",
        }));

        Assert.That(ex!.Message, Does.Contain("12"));
        Assert.That(db.PasswordResetTokens.Single().UsedAtUtc, Is.Null);
    }

    [Test]
    public async Task B13_U12_RequestPasswordResetAsync_OnlyQueuesTheNormalisedEmail_WithNoLookupAndNoEmail()
    {
        var users = new Mock<IUserRepository>(MockBehavior.Strict);
        var service = CreateService(out var db, out var email, out var queue, users.Object);

        await service.RequestPasswordResetAsync(new ForgotPasswordRequestModel { Email = "  Person@Example.com " });

        Assert.That(queue.PendingCount, Is.EqualTo(1));
        Assert.That(await queue.DequeueAsync(CancellationToken.None), Is.EqualTo("PERSON@EXAMPLE.COM"));
        users.VerifyNoOtherCalls();
        Assert.That(email.Messages, Is.Empty);
        Assert.That(db.PasswordResetTokens.Count(), Is.EqualTo(0));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task B13_U12_RequestPasswordResetAsync_BlankEmail_QueuesNothing(string? blank)
    {
        var service = CreateService(out _, out _, out var queue, new Mock<IUserRepository>(MockBehavior.Strict).Object);

        await service.RequestPasswordResetAsync(new ForgotPasswordRequestModel { Email = blank! });

        Assert.That(queue.PendingCount, Is.EqualTo(0));
    }

    [Test]
    public async Task B13_U12_ProcessPasswordResetRequestAsync_UnknownOrInactiveEmail_DoesNothing()
    {
        var service = CreateService(out var db, out var email);
        db.Users.Add(new User
        {
            Email = "inactive@example.com",
            NormalizedEmail = "INACTIVE@EXAMPLE.COM",
            PasswordHash = "existing-hash",
            IsActive = false,
            CreatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        await service.ProcessPasswordResetRequestAsync("NOBODY@EXAMPLE.COM");
        await service.ProcessPasswordResetRequestAsync("INACTIVE@EXAMPLE.COM");

        Assert.That(db.PasswordResetTokens.Count(), Is.EqualTo(0));
        Assert.That(email.Messages, Is.Empty);
    }

    [Test]
    public async Task B13_R3_ProcessPasswordResetRequestAsync_CollationOnlyMatch_SendsNothing()
    {
        var real = new User
        {
            Email = "strasse@example.com",
            NormalizedEmail = "STRASSE@EXAMPLE.COM",
            PasswordHash = "existing-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
        };
        var users = new Mock<IUserRepository>();
        users.Setup(u => u.GetByNormalizedEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(real);
        var service = CreateService(out var db, out var email, out _, users.Object);

        await service.ProcessPasswordResetRequestAsync("STRA\u00DFE@EXAMPLE.COM");

        Assert.That(email.Messages, Is.Empty, "no reset email to the real inbox for a spelling the collation alone matches");
        Assert.That(db.PasswordResetTokens.Count(), Is.EqualTo(0));
    }

    [Test]
    public async Task B13_U13_ProcessPasswordResetRequestAsync_SmtpFailure_IsLoggedNotThrown()
    {
        var service = CreateService(out var db, out var email);
        email.FailFor = "person@example.com";
        db.Users.Add(new User
        {
            Email = "person@example.com",
            NormalizedEmail = "PERSON@EXAMPLE.COM",
            PasswordHash = "existing-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        Assert.DoesNotThrowAsync(() => service.ProcessPasswordResetRequestAsync("PERSON@EXAMPLE.COM"));
        Assert.That(db.PasswordResetTokens.Count(), Is.EqualTo(1), "the token is saved before sending");
    }

    [Test]
    public async Task B13_R2_ProcessPasswordResetRequestAsync_SendsAtMostTheHourlyCapToOneInbox()
    {
        // Cooldown 0 in this fixture; the cap (default 3 an hour) is the only limit across addresses.
        var service = CreateService(out var db, out var email);
        db.Users.Add(new User
        {
            Email = "person@example.com",
            NormalizedEmail = "PERSON@EXAMPLE.COM",
            PasswordHash = "existing-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();

        for (var request = 0; request < 5; request++)
            await service.ProcessPasswordResetRequestAsync("PERSON@EXAMPLE.COM");

        Assert.That(email.Messages, Has.Count.EqualTo(3));
        Assert.That(db.PasswordResetTokens.Count(), Is.EqualTo(3));
    }

    [Test]
    public void B13_U13_FullQueue_DropsTheRequest_AndStillReturns()
    {
        var queue = new PasswordResetRequestQueue(Options.Create(new PasswordResetOptions { QueueCapacity = 1 }));

        Assert.That(queue.TryEnqueue("A@EXAMPLE.COM"), Is.True);
        Assert.That(queue.TryEnqueue("B@EXAMPLE.COM"), Is.False);
        Assert.That(queue.PendingCount, Is.EqualTo(1));
    }

    private static AuthService CreateService(out UserManagementDbContext db, out CapturingEmailSender email)
        => CreateService(out db, out email, out _);

    private static AuthService CreateService(
        out UserManagementDbContext db,
        out CapturingEmailSender email,
        out PasswordResetRequestQueue queue,
        IUserRepository? users = null)
    {
        var options = new DbContextOptionsBuilder<UserManagementDbContext>()
            .UseInMemoryDatabase($"auth-reset-tests-{Guid.NewGuid()}")
            .Options;
        db = new UserManagementDbContext(options);
        email = new CapturingEmailSender();
        var passwordReset = new PasswordResetOptions { TokenExpirationMinutes = 30, RequestCooldownSeconds = 0 };
        queue = new PasswordResetRequestQueue(Options.Create(passwordReset));
        var lockoutOptions = new SignInLockoutOptions();
        var lockout = new SignInLockoutService(
            new UserRepository(db),
            new InMemorySignInAttemptStore(Options.Create(lockoutOptions)),
            new SignInAccountLocks(),
            TimeProvider.System,
            Options.Create(lockoutOptions),
            Options.Create(new AuthRateLimitingOptions()),
            NullLogger<SignInLockoutService>.Instance);

        return new AuthService(
            users ?? new UserRepository(db),
            new RefreshTokenRepository(db),
            new UserRoleRepository(db),
            new PasswordResetTokenRepository(db),
            new BcryptPasswordHasher(),
            new PasswordPolicyValidator(Options.Create(new PasswordPolicyOptions())),
            email,
            Mock.Of<IJwtTokenService>(),
            Options.Create(new JwtTokenOptions()),
            Options.Create(new SmtpOptions { WebAppBaseUrl = "http://localhost:3000" }),
            Options.Create(passwordReset),
            Options.Create(new RegistrationOptions()),
            lockout,
            queue,
            NullLogger<AuthService>.Instance);
    }
}
