using Pukar.Usermanagement.Application.Options;

namespace Pukar.Usermanagement.Application.Services.SignIn;

/// <summary>
/// In-memory sign-in counters (B13), one per process (singleton):
/// <list type="bullet">
/// <item>Tier 1: failed sign-ins per (email key, client address) in a fixed window. A running attempt holds a
/// slot, so parallel requests cannot get past the limit; a success gives its slot back, a failure keeps it.</item>
/// <item>Shadow states: the account lockout state of emails that have no active account, so they get the same
/// answers as real accounts without creating database rows.</item>
/// </list>
/// Keys are <see cref="Helpers.AuthEmailKey"/> values, never raw emails. Every method takes the current time so the
/// store never reads a clock itself. The store stays bounded: entries expire, each email key holds a limited number of
/// addresses, and the number of shadow states is capped.
/// </summary>
public interface ISignInAttemptStore
{
    /// <summary>
    /// Takes a slot for a sign-in attempt for (<paramref name="emailKey"/>, <paramref name="address"/>). Returns false,
    /// with the time left in the window, when failures plus running attempts have reached the limit.
    /// </summary>
    bool TryReserve(string emailKey, string address, FixedWindowLimitOptions limit, DateTime nowUtc, out TimeSpan retryAfter);

    /// <summary>Turns a reserved slot into a counted failure (starting the window if none is open).</summary>
    void RecordFailure(string emailKey, string address, FixedWindowLimitOptions limit, DateTime nowUtc);

    /// <summary>Gives a reserved slot back without counting anything.</summary>
    void Release(string emailKey, string address);

    /// <summary>Removes the tier-1 counter for one (email key, address), e.g. after a successful sign-in.</summary>
    void ClearAddress(string emailKey, string address);

    /// <summary>Removes every tier-1 counter and the shadow state for an email key in one step, e.g. after a password reset.</summary>
    void ClearEmail(string emailKey);

    /// <summary>The shadow lockout state for an email with no active account (<see cref="SignInLockoutState.Empty"/> when none).</summary>
    SignInLockoutState GetShadowState(string emailKey, DateTime nowUtc);

    /// <summary>
    /// Records one failed sign-in in the shadow state, atomically, using <see cref="SignInLockoutPolicy"/> with the
    /// configured <see cref="SignInLockoutOptions"/>.
    /// </summary>
    SignInLockoutResult RecordShadowFailure(string emailKey, DateTime nowUtc);
}
