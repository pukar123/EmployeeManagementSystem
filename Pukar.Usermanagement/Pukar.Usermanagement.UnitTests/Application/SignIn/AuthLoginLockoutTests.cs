using Moq;
using Pukar.Shared;
using Pukar.Usermanagement.Application.Helpers;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Application.Services.SignIn;
using Pukar.Usermanagement.Contracts.Auth;
using Pukar.Usermanagement.Contracts.Users;
using Pukar.Usermanagement.Domain.DbModels;
using Pukar.Usermanagement.Domain.Repositories.Interface;
using Pukar.Usermanagement.Infrastructure.Repositories;
using Pukar.Usermanagement.UnitTests.TestSupport;

namespace Pukar.Usermanagement.UnitTests.Application.SignIn;

/// <summary>
/// B13 U6–U10: <c>AuthService.LoginAsync</c> with both protection tiers, counted password checks and a fake clock.
/// Tier 1 is set high here (except where a test is about it) so the account tier can be reached from one address.
/// </summary>
[TestFixture]
public sealed class AuthLoginLockoutTests
{
    private const string Password = "B13-Correct-Horse-42!";
    private const string Wrong = "Wrong-password-1";
    private const string AddressA = "10.13.0.1";
    private const string AddressB = "10.13.0.2";

    private static SignInTestContext NewContext(int tierOneLimit = 1000)
        => new(
            new SignInLockoutOptions { AccountThreshold = 3, BaseLockoutSeconds = 60, MaxLockoutSeconds = 900 },
            new AuthRateLimitingOptions { SignInPerEmail = FixedWindowLimitOptions.Of(tierOneLimit, 900) });

    [Test]
    public void B13_U6_UnknownEmail_ChecksTheDummyHashOnce_Returns400_AndWritesNothing()
    {
        using var context = NewContext();
        var users = new Mock<IUserRepository>(MockBehavior.Strict);
        users.Setup(u => u.GetByNormalizedEmailAsync("NOBODY@EXAMPLE.COM", It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);
        var service = context.CreateAuthService(users.Object);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => service.LoginAsync(
            new LoginRequestModel { Email = "nobody@example.com", Password = Wrong }, null, AddressA));

        Assert.That(ex!.Message, Is.EqualTo("Invalid email or password."));
        Assert.That(context.Hasher.VerifiedAgainst, Is.EqualTo(new[] { context.Hasher.DummyHash }));
        users.Verify(u => u.GetByNormalizedEmailAsync("NOBODY@EXAMPLE.COM", It.IsAny<CancellationToken>()), Times.Once);
        users.VerifyNoOtherCalls();
    }

    [Test]
    public async Task B13_U6_InactiveUser_ChecksTheDummyHashOnce_EvenWithTheRightPassword()
    {
        using var context = NewContext();
        var user = await context.AddUserAsync("inactive@example.com", Password, isActive: false);
        var service = context.CreateAuthService();

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => service.LoginAsync(
            new LoginRequestModel { Email = "inactive@example.com", Password = Password }, null, AddressA));

        Assert.That(ex!.Message, Is.EqualTo("Invalid email or password."));
        Assert.That(context.Hasher.VerifiedAgainst, Is.EqualTo(new[] { context.Hasher.DummyHash }));
        var saved = context.ReadUser(user.Id);
        Assert.That(saved.FailedSignInCount, Is.EqualTo(0), "an inactive account uses the shadow state, not its row");
        Assert.That(saved.LastFailedSignInAtUtc, Is.Null);
    }

    [TestCase("stra\u00DFe@example.com", TestName = "B13_R3 sharp s spelling takes the unknown path")]
    [TestCase("str\u00E6sse@example.com", TestName = "B13_R3 ae ligature spelling takes the unknown path")]
    [TestCase("stra\u2060sse@example.com", TestName = "B13_R3 word joiner spelling takes the unknown path")]
    public async Task B13_R3_CollationOnlyMatch_IsTreatedAsUnknown(string variant)
    {
        // The database collation may return the "strasse"/"straesse" row for these spellings; the service must accept a row
        // only when its stored NormalizedEmail is exactly the canonical form, otherwise use the unknown-email path.
        using var context = NewContext();
        var real = await context.AddUserAsync("strasse@example.com", Password);
        var users = new Mock<IUserRepository>();
        users.Setup(u => u.GetByNormalizedEmailAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(real);
        var service = context.CreateAuthService(users.Object);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => service.LoginAsync(
            new LoginRequestModel { Email = variant, Password = Password }, null, AddressA));

        Assert.That(ex!.Message, Is.EqualTo("Invalid email or password."));
        Assert.That(context.Hasher.VerifiedAgainst, Is.EqualTo(new[] { context.Hasher.DummyHash }), "one dummy check, as for an unknown email");
        var saved = context.ReadUser(real.Id);
        Assert.That(saved.FailedSignInCount, Is.EqualTo(0), "the real account's counter is not touched");
        Assert.That(saved.LastFailedSignInAtUtc, Is.Null);
        Assert.That(context.Store.GetShadowState(AuthEmailKey.For(variant)!, context.Clock.UtcNow).FailedSignInCount, Is.EqualTo(1),
            "the failure went to the variant's own shadow state");
        users.Verify(u => u.Update(It.IsAny<User>()), Times.Never);
        users.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task B13_U7_LockedUser_RightPassword_IsRefusedWithTheTimeLeft_WithoutACheckOrAWrite()
    {
        using var context = NewContext();
        var user = await context.AddUserAsync("locked@example.com", Password);
        var service = context.CreateAuthService();
        await FailAsync(service, "locked@example.com", 3);
        var lockedRow = context.ReadUser(user.Id);
        var checksBefore = context.Hasher.VerifyCount;
        context.Clock.Advance(TimeSpan.FromSeconds(20));

        var ex = Assert.ThrowsAsync<TooManyAttemptsException>(() => service.LoginAsync(
            new LoginRequestModel { Email = "locked@example.com", Password = Password }, null, AddressB));

        Assert.That(ex!.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(40)));
        Assert.That(ex.LimitName, Is.EqualTo(SignInLockoutService.AccountLimitName));
        Assert.That(context.Hasher.VerifyCount, Is.EqualTo(checksBefore), "no password check while locked");
        var after = context.ReadUser(user.Id);
        Assert.Multiple(() =>
        {
            Assert.That(after.LockoutEndUtc, Is.EqualTo(lockedRow.LockoutEndUtc));
            Assert.That(after.LockoutCount, Is.EqualTo(1));
            Assert.That(after.FailedSignInCount, Is.EqualTo(0));
            Assert.That(after.LastFailedSignInAtUtc, Is.EqualTo(lockedRow.LastFailedSignInAtUtc));
            Assert.That(after.LastLoginAtUtc, Is.Null);
        });
    }

    [Test]
    public async Task B13_U8_UnknownEmail_GetsTheSameLockoutAsARealAccount()
    {
        using var context = NewContext();
        await context.AddUserAsync("real@example.com", Password);
        var service = context.CreateAuthService();

        var realStatuses = await FailAsync(service, "real@example.com", 3);
        var shadowStatuses = await FailAsync(service, "ghost@example.com", 3);
        context.Clock.Advance(TimeSpan.FromSeconds(15));
        var checksBefore = context.Hasher.VerifyCount;

        var real = Assert.ThrowsAsync<TooManyAttemptsException>(() => service.LoginAsync(
            new LoginRequestModel { Email = "real@example.com", Password = Password }, null, AddressB));
        var shadow = Assert.ThrowsAsync<TooManyAttemptsException>(() => service.LoginAsync(
            new LoginRequestModel { Email = "ghost@example.com", Password = Password }, null, AddressB));

        Assert.That(shadowStatuses, Is.EqualTo(realStatuses));
        Assert.That(shadow!.RetryAfter, Is.EqualTo(real!.RetryAfter));
        Assert.That(shadow.LimitName, Is.EqualTo(real.LimitName));
        Assert.That(context.Hasher.VerifyCount, Is.EqualTo(checksBefore), "locked attempts make no password check, real or shadow");
    }

    [Test]
    public async Task B13_U9_Success_ResetsTheLockoutFields_KeepsTheLastFailure_AndClearsTierOneForThatAddressOnly()
    {
        using var context = NewContext(tierOneLimit: 5);
        var user = await context.AddUserAsync("success@example.com", Password);
        var service = context.CreateAuthService();
        await FailAsync(service, "success@example.com", 1, AddressA);
        await FailAsync(service, "success@example.com", 1, AddressB);
        var lastFailure = context.ReadUser(user.Id).LastFailedSignInAtUtc;
        context.Clock.Advance(TimeSpan.FromSeconds(5));

        var result = await service.LoginAsync(new LoginRequestModel { Email = "success@example.com", Password = Password }, null, AddressA);

        Assert.That(result.AccessToken, Is.EqualTo("access-token"));
        var saved = context.ReadUser(user.Id);
        Assert.Multiple(() =>
        {
            Assert.That(saved.FailedSignInCount, Is.EqualTo(0));
            Assert.That(saved.FailedSignInWindowStartUtc, Is.Null);
            Assert.That(saved.LockoutCount, Is.EqualTo(0));
            Assert.That(saved.LockoutEndUtc, Is.Null);
            Assert.That(saved.LastLoginAtUtc, Is.EqualTo(context.Clock.UtcNow));
            Assert.That(saved.LastFailedSignInAtUtc, Is.EqualTo(lastFailure), "history field is kept");
        });

        // Address A starts again from zero; address B still has its failure (limit 5 -> 4 more allowed).
        var key = AuthEmailKey.For("success@example.com")!;
        var limit = context.RateLimiting.SignInPerEmail;
        Assert.That(ReserveAndRelease(context, key, AddressA, limit, 5), Is.True, "address A was cleared");
        Assert.That(ReserveAndRelease(context, key, AddressB, limit, 4), Is.True);
        Assert.That(ReserveAndRelease(context, key, AddressB, limit, 5), Is.False, "address B keeps its failure");
    }

    [Test]
    public async Task B13_U9_TierOne_RefusesTheSixthAttemptFromOneAddress_WithoutTouchingTheDatabase()
    {
        using var context = NewContext(tierOneLimit: 2);
        var service = context.CreateAuthService();
        await FailAsync(service, "tier1@example.com", 2, AddressA);
        var checksBefore = context.Hasher.VerifyCount;

        var users = new Mock<IUserRepository>(MockBehavior.Strict);
        var strictService = context.CreateAuthService(users.Object);
        var ex = Assert.ThrowsAsync<TooManyAttemptsException>(() => strictService.LoginAsync(
            new LoginRequestModel { Email = "tier1@example.com", Password = Password }, null, AddressA));

        Assert.That(ex!.LimitName, Is.EqualTo(SignInLockoutService.AddressLimitName));
        Assert.That(ex.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(900)));
        Assert.That(context.Hasher.VerifyCount, Is.EqualTo(checksBefore));
        users.VerifyNoOtherCalls();
    }

    [Test]
    public async Task B13_U10_ResetPassword_ClearsTheLockoutAndEveryTierOneCounterForTheEmail()
    {
        using var context = NewContext(tierOneLimit: 2);
        var user = await context.AddUserAsync("reset@example.com", Password);
        var service = context.CreateAuthService();
        await LockWithTierOneAsync(context, service, "reset@example.com");
        const string rawToken = "b13-reset-token";
        context.Db.PasswordResetTokens.Add(new PasswordResetToken
        {
            UserId = user.Id,
            TokenHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawToken))),
            ExpiresAtUtc = DateTime.UtcNow.AddMinutes(30),
            CreatedAtUtc = DateTime.UtcNow,
        });
        await context.Db.SaveChangesAsync();

        await service.ResetPasswordAsync(new ResetPasswordRequestModel { Token = rawToken, NewPassword = "B13-New-Password-77!" });

        AssertCleared(context, user.Id, "reset@example.com");
        var signIn = await service.LoginAsync(new LoginRequestModel { Email = "reset@example.com", Password = "B13-New-Password-77!" }, null, AddressA);
        Assert.That(signIn.AccessToken, Is.Not.Empty);
    }

    [Test]
    public async Task B13_U10_AdminSetPassword_ClearsTheLockoutAndEveryTierOneCounterForTheEmail()
    {
        using var context = NewContext(tierOneLimit: 2);
        var user = await context.AddUserAsync("admin-set@example.com", Password);
        var service = context.CreateAuthService();
        await LockWithTierOneAsync(context, service, "admin-set@example.com");

        var ok = await context.CreateUserAdminService().AdminSetPasswordAsync(
            user.Id, new AdminSetPasswordRequestModel { NewPassword = "B13-Admin-Set-88!" });

        Assert.That(ok, Is.True);
        AssertCleared(context, user.Id, "admin-set@example.com");
    }

    [Test]
    public void B13_U10_SeedResetPath_ResetsTheFourFields_AndKeepsTheHistory()
    {
        var last = new DateTime(2026, 11, 30, 11, 0, 0, DateTimeKind.Utc);
        var user = new User
        {
            FailedSignInCount = 4,
            FailedSignInWindowStartUtc = last,
            LastFailedSignInAtUtc = last,
            LockoutCount = 3,
            LockoutEndUtc = last.AddMinutes(8),
        };

        // The seed services (EMS.API and the UM host) call this when SeedAdmin:ResetExistingPassword is true.
        user.ResetSignInLockout();

        Assert.Multiple(() =>
        {
            Assert.That(user.FailedSignInCount, Is.EqualTo(0));
            Assert.That(user.FailedSignInWindowStartUtc, Is.Null);
            Assert.That(user.LockoutCount, Is.EqualTo(0));
            Assert.That(user.LockoutEndUtc, Is.Null);
            Assert.That(user.LastFailedSignInAtUtc, Is.EqualTo(last));
        });
    }

    [Test]
    public async Task B13_U7_LockoutOff_NeverLocks_AndWritesNoLockoutFields()
    {
        using var context = new SignInTestContext(
            new SignInLockoutOptions { Enabled = false, AccountThreshold = 3 },
            new AuthRateLimitingOptions { Enabled = false });
        var user = await context.AddUserAsync("off@example.com", Password);
        var service = context.CreateAuthService();

        await FailAsync(service, "off@example.com", 10);
        var signIn = await service.LoginAsync(new LoginRequestModel { Email = "off@example.com", Password = Password }, null, AddressA);

        Assert.That(signIn.AccessToken, Is.Not.Empty);
        Assert.That(context.ReadUser(user.Id).LastFailedSignInAtUtc, Is.Null);
    }

    private static async Task LockWithTierOneAsync(SignInTestContext context, Pukar.Usermanagement.Application.Services.Auth.AuthService service, string email)
    {
        // Two failures from A (tier 1 full for A) and one from B: the account threshold of 3 is reached.
        await FailAsync(service, email, 2, AddressA);
        await FailAsync(service, email, 1, AddressB);
        Assert.ThrowsAsync<TooManyAttemptsException>(() => service.LoginAsync(new LoginRequestModel { Email = email, Password = Password }, null, AddressA));
        Assert.That(context.Store.CounterCount, Is.GreaterThan(0));
    }

    private static void AssertCleared(SignInTestContext context, int userId, string email)
    {
        var saved = context.ReadUser(userId);
        Assert.Multiple(() =>
        {
            Assert.That(saved.FailedSignInCount, Is.EqualTo(0));
            Assert.That(saved.FailedSignInWindowStartUtc, Is.Null);
            Assert.That(saved.LockoutCount, Is.EqualTo(0));
            Assert.That(saved.LockoutEndUtc, Is.Null);
            Assert.That(saved.LastFailedSignInAtUtc, Is.Not.Null, "history field is kept");
        });

        var key = AuthEmailKey.For(email)!;
        var limit = context.RateLimiting.SignInPerEmail;
        Assert.That(ReserveAndRelease(context, key, AddressA, limit, limit.PermitLimit), Is.True, "address A was cleared");
        Assert.That(ReserveAndRelease(context, key, AddressB, limit, limit.PermitLimit), Is.True, "address B was cleared");
    }

    /// <summary>True when <paramref name="count"/> slots can be taken at once for (key, address); gives them all back.</summary>
    private static bool ReserveAndRelease(SignInTestContext context, string key, string address, FixedWindowLimitOptions limit, int count)
    {
        var taken = 0;
        try
        {
            for (; taken < count; taken++)
            {
                if (!context.Store.TryReserve(key, address, limit, context.Clock.UtcNow, out _))
                    return false;
            }

            return true;
        }
        finally
        {
            for (var i = 0; i < taken; i++)
                context.Store.Release(key, address);
        }
    }

    private static async Task<List<string>> FailAsync(
        Pukar.Usermanagement.Application.Services.Auth.AuthService service, string email, int count, string address = AddressA)
    {
        var outcomes = new List<string>();
        for (var i = 0; i < count; i++)
        {
            try
            {
                await service.LoginAsync(new LoginRequestModel { Email = email, Password = Wrong }, null, address);
                outcomes.Add("200");
            }
            catch (BusinessRuleException ex)
            {
                outcomes.Add("400 " + ex.Message);
            }
            catch (TooManyAttemptsException ex)
            {
                outcomes.Add($"429 {ex.RetryAfter.TotalSeconds}");
            }
        }

        return outcomes;
    }
}
