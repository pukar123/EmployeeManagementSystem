using Pukar.Usermanagement.Domain.DbModels;

namespace Pukar.Usermanagement.Application.Services.SignIn;

/// <summary>
/// The two sign-in protection tiers (B13): failed sign-ins per (email, address) in memory, and the progressive
/// account lockout on the user row (or in a shadow state for emails with no active account).
/// Refusals throw <see cref="Pukar.Shared.TooManyAttemptsException"/>.
/// </summary>
public interface ISignInLockoutService
{
    /// <summary>The current time from the injected clock.</summary>
    DateTime UtcNow { get; }

    /// <summary>Tier 1: takes a slot for this (email, address) or throws when the limit has been reached.</summary>
    SignInAttempt BeginAttempt(string email, string? clientAddress);

    /// <summary>Tier 2: throws when the account (or the shadow state for an email with no active account) is locked.</summary>
    void ThrowIfLocked(SignInAttempt attempt, User? activeUser);

    /// <summary>Records a failed sign-in in both tiers. <paramref name="activeUser"/> is null when there is no active account.</summary>
    Task RecordFailureAsync(SignInAttempt attempt, User? activeUser, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a successful sign-in: clears the lockout fields and sets <see cref="User.LastLoginAtUtc"/> in one save,
    /// and clears the tier-1 counter for this (email, address). Returns the sign-in time.
    /// </summary>
    Task<DateTime> RecordSuccessAsync(SignInAttempt attempt, User user, CancellationToken cancellationToken = default);

    /// <summary>
    /// After a password is set (reset-password, admin set-password, invitation acceptance): clears the user's lockout
    /// fields (the caller saves) and every in-memory counter for the user's email, so they can sign in straight away.
    /// </summary>
    void ClearAfterPasswordSet(User user);
}
