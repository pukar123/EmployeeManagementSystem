namespace Pukar.Usermanagement.Application.Services.SignIn;

/// <summary>
/// The lockout state of one account (from its user row) or of one email with no active account (shadow state).
/// </summary>
/// <param name="FailedSignInCount">Failures in the current counting window.</param>
/// <param name="FailedSignInWindowStartUtc">Start of the current counting window, or null when none is open.</param>
/// <param name="LockoutCount">Lockouts since the last successful sign-in or password reset.</param>
/// <param name="LockoutEndUtc">Locked while the current time is before this value.</param>
public sealed record SignInLockoutState(
    int FailedSignInCount,
    DateTime? FailedSignInWindowStartUtc,
    int LockoutCount,
    DateTime? LockoutEndUtc)
{
    /// <summary>No failures, never locked.</summary>
    public static SignInLockoutState Empty { get; } = new(0, null, 0, null);
}
