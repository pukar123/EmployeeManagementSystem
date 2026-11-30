using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pukar.Shared;
using Pukar.Usermanagement.Application.Helpers;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Domain.DbModels;
using Pukar.Usermanagement.Domain.Repositories.Interface;

namespace Pukar.Usermanagement.Application.Services.SignIn;

/// <inheritdoc cref="ISignInLockoutService"/>
public sealed class SignInLockoutService : ISignInLockoutService
{
    /// <summary>Limit name for a tier-1 refusal (the B05 per-email policy name, kept for the logs).</summary>
    public const string AddressLimitName = "auth-sign-in-email";

    /// <summary>Limit name for an account (or shadow) lockout refusal.</summary>
    public const string AccountLimitName = "auth-sign-in-lockout";

    /// <summary>Address used when the host gives none.</summary>
    public const string UnknownAddress = "unknown";

    private readonly IUserRepository _users;
    private readonly ISignInAttemptStore _store;
    private readonly SignInAccountLocks _locks;
    private readonly TimeProvider _time;
    private readonly SignInLockoutOptions _lockout;
    private readonly AuthRateLimitingOptions _rateLimiting;
    private readonly ILogger<SignInLockoutService> _logger;

    public SignInLockoutService(
        IUserRepository users,
        ISignInAttemptStore store,
        SignInAccountLocks locks,
        TimeProvider time,
        IOptions<SignInLockoutOptions> lockout,
        IOptions<AuthRateLimitingOptions> rateLimiting,
        ILogger<SignInLockoutService> logger)
    {
        _users = users;
        _store = store;
        _locks = locks;
        _time = time;
        _lockout = lockout.Value;
        _rateLimiting = rateLimiting.Value;
        _logger = logger;
    }

    public DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    public SignInAttempt BeginAttempt(string email, string? clientAddress)
    {
        var emailKey = AuthEmailKey.For(email);
        var address = string.IsNullOrWhiteSpace(clientAddress) ? UnknownAddress : clientAddress;
        if (!_rateLimiting.Enabled || emailKey is null || _rateLimiting.SignInPerEmail is null)
            return new SignInAttempt(null, emailKey, address, null);

        if (!_store.TryReserve(emailKey, address, _rateLimiting.SignInPerEmail, UtcNow, out var retryAfter))
            throw new TooManyAttemptsException(retryAfter, AddressLimitName);

        return new SignInAttempt(_store, emailKey, address, _rateLimiting.SignInPerEmail);
    }

    public void ThrowIfLocked(SignInAttempt attempt, User? activeUser)
    {
        if (!_lockout.Enabled)
            return;

        var nowUtc = UtcNow;
        SignInLockoutState? state = activeUser is not null
            ? activeUser.ToSignInLockoutState()
            : attempt.EmailKey is null ? null : _store.GetShadowState(attempt.EmailKey, nowUtc);

        if (state is null || !SignInLockoutPolicy.IsLocked(state, nowUtc))
            return;

        // A locked attempt is not a failure: give the tier-1 slot back and leave the lockout as it is.
        attempt.Release();
        throw new TooManyAttemptsException(SignInLockoutPolicy.RemainingLockout(state, nowUtc), AccountLimitName);
    }

    public async Task RecordFailureAsync(SignInAttempt attempt, User? activeUser, CancellationToken cancellationToken = default)
    {
        attempt.RecordFailure(UtcNow);
        if (!_lockout.Enabled)
            return;

        if (activeUser is null)
        {
            if (attempt.EmailKey is null)
                return;

            var shadow = _store.RecordShadowFailure(attempt.EmailKey, UtcNow);
            if (shadow.LockoutStarted)
                LogLockoutStarted(null, shadow);
            return;
        }

        // Read-modify-write under the account's lock, from fresh values: the tracked entity may be stale.
        using (await _locks.AcquireAsync(AccountLockKey(activeUser), cancellationToken))
        {
            await _users.ReloadAsync(activeUser, cancellationToken);
            var nowUtc = UtcNow;
            var result = SignInLockoutPolicy.RecordFailure(activeUser.ToSignInLockoutState(), nowUtc, _lockout);
            activeUser.ApplySignInLockoutState(result.State);
            activeUser.LastFailedSignInAtUtc = nowUtc;
            await _users.SaveChangesAsync(cancellationToken);

            if (result.LockoutStarted)
                LogLockoutStarted(activeUser.Id, result);
        }
    }

    public async Task<DateTime> RecordSuccessAsync(SignInAttempt attempt, User user, CancellationToken cancellationToken = default)
    {
        DateTime nowUtc;
        using (await _locks.AcquireAsync(AccountLockKey(user), cancellationToken))
        {
            await _users.ReloadAsync(user, cancellationToken);
            nowUtc = UtcNow;
            user.ResetSignInLockout();
            user.LastLoginAtUtc = nowUtc;
            await _users.SaveChangesAsync(cancellationToken);
        }

        attempt.Release();
        if (attempt.EmailKey is not null)
            _store.ClearAddress(attempt.EmailKey, attempt.Address);

        return nowUtc;
    }

    public void ClearAfterPasswordSet(User user)
    {
        user.ResetSignInLockout();
        var emailKey = AuthEmailKey.For(user.Email);
        if (emailKey is not null)
            _store.ClearEmail(emailKey);
    }

    private static string AccountLockKey(User user) => $"user:{user.Id}";

    private void LogLockoutStarted(int? userId, SignInLockoutResult result)
    {
        // User id (or "no active account"), lockout number and length only: never the email, address or password.
        _logger.LogWarning(
            "Sign-in lockout started for {Account}: lockout {LockoutNumber}, {LockoutSeconds}s.",
            userId is null ? "no active account" : $"user {userId}",
            result.State.LockoutCount,
            (int)result.LockoutLength.TotalSeconds);
    }
}
