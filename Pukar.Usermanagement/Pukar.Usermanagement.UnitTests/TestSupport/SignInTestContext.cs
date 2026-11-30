using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Pukar.Shared;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Application.Services.Auth;
using Pukar.Usermanagement.Application.Services.Jwt;
using Pukar.Usermanagement.Application.Services.Password;
using Pukar.Usermanagement.Application.Services.SignIn;
using Pukar.Usermanagement.Application.Services.Users;
using Pukar.Usermanagement.Domain.Database;
using Pukar.Usermanagement.Domain.DbModels;
using Pukar.Usermanagement.Domain.Repositories.Interface;
using Pukar.Usermanagement.Infrastructure.Repositories;
using Pukar.Usermanagement.Infrastructure.Services;

namespace Pukar.Usermanagement.UnitTests.TestSupport;

/// <summary>
/// The real sign-in, lockout and password-reset services on an InMemory database, with a fake clock, a counting
/// hasher, the real in-memory attempt store and a capturing email sender (B13 unit tests).
/// </summary>
internal sealed class SignInTestContext : IDisposable
{
    private readonly string _databaseName = $"b13-unit-{Guid.NewGuid():N}";

    public SignInTestContext(
        SignInLockoutOptions? lockout = null,
        AuthRateLimitingOptions? rateLimiting = null,
        PasswordResetOptions? passwordReset = null)
    {
        Lockout = lockout ?? new SignInLockoutOptions();
        RateLimiting = rateLimiting ?? new AuthRateLimitingOptions();
        PasswordReset = passwordReset ?? new PasswordResetOptions { RequestCooldownSeconds = 0 };
        Store = new InMemorySignInAttemptStore(Options.Create(Lockout));
        Queue = new PasswordResetRequestQueue(Options.Create(PasswordReset));
        Db = NewDbContext();
    }

    public FakeClock Clock { get; } = new();

    public CountingPasswordHasher Hasher { get; } = new();

    public CapturingEmailSender Email { get; } = new();

    public SignInAccountLocks Locks { get; } = new();

    public InMemorySignInAttemptStore Store { get; }

    public PasswordResetRequestQueue Queue { get; }

    public SignInLockoutOptions Lockout { get; }

    public AuthRateLimitingOptions RateLimiting { get; }

    public PasswordResetOptions PasswordReset { get; }

    /// <summary>The database context the services built by this context use.</summary>
    public UserManagementDbContext Db { get; }

    /// <summary>A separate context on the same database, for reading what was saved.</summary>
    public UserManagementDbContext NewDbContext()
        => new(new DbContextOptionsBuilder<UserManagementDbContext>().UseInMemoryDatabase(_databaseName).Options);

    public async Task<User> AddUserAsync(string email, string password, bool isActive = true)
    {
        var user = new User
        {
            Email = email,
            NormalizedEmail = EmailNormalizer.Normalize(email),
            PasswordHash = Hasher.HashPassword(password),
            UserName = "B13 Unit",
            IsActive = isActive,
            CreatedAtUtc = Clock.UtcNow,
        };
        Db.Users.Add(user);
        await Db.SaveChangesAsync();
        return user;
    }

    /// <summary>The saved user row, read with a fresh context.</summary>
    public User ReadUser(int id)
    {
        using var db = NewDbContext();
        return db.Users.AsNoTracking().Single(u => u.Id == id);
    }

    public SignInLockoutService CreateLockoutService()
        => new(
            new UserRepository(Db),
            Store,
            Locks,
            Clock,
            Options.Create(Lockout),
            Options.Create(RateLimiting),
            NullLogger<SignInLockoutService>.Instance);

    public AuthService CreateAuthService(IUserRepository? users = null)
    {
        var jwt = new Mock<IJwtTokenService>();
        var expires = DateTime.UtcNow.AddMinutes(15);
        jwt.Setup(j => j.CreateAccessToken(
                It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<IReadOnlyList<string>>(),
                It.IsAny<DateTime>(), out expires))
            .Returns("access-token");

        return new AuthService(
            users ?? new UserRepository(Db),
            new RefreshTokenRepository(Db),
            new UserRoleRepository(Db),
            new PasswordResetTokenRepository(Db),
            Hasher,
            new PasswordPolicyValidator(Options.Create(new PasswordPolicyOptions())),
            Email,
            jwt.Object,
            Options.Create(new JwtTokenOptions()),
            Options.Create(new SmtpOptions { WebAppBaseUrl = "http://localhost:3000" }),
            Options.Create(PasswordReset),
            Options.Create(new RegistrationOptions()),
            CreateLockoutService(),
            Queue,
            NullLogger<AuthService>.Instance);
    }

    public UserAdminService CreateUserAdminService()
        => new(new UserRepository(Db), Hasher, CreateLockoutService());

    public void Dispose()
    {
        Db.Dispose();
        Locks.Dispose();
    }
}
