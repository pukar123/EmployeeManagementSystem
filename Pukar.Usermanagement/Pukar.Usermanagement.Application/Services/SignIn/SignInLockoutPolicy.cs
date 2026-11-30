using Pukar.Usermanagement.Application.Options;

namespace Pukar.Usermanagement.Application.Services.SignIn;

/// <summary>
/// The account lockout rules (B13), with no I/O, used for real accounts and for shadow states alike.
/// <list type="bullet">
/// <item>Failures are counted in a counting window that starts at its first failure.</item>
/// <item>Reaching <see cref="SignInLockoutOptions.AccountThreshold"/> failures in one window locks the account and
/// closes the window.</item>
/// <item>The n-th lockout since the last success or password reset lasts
/// min(Base × Growth^(n − 1), Max): 1, 2, 4, 8, 15, 15 … minutes with the defaults. Never permanent.</item>
/// <item>Attempts while locked change nothing.</item>
/// <item>Lockout history lapses: <see cref="LockoutHistoryRetention"/> after the last lockout ended, the lockout count
/// counts as zero again. Real accounts and shadow states follow the same rule, so they cannot be told apart over time
/// (B13 round 2, review C4).</item>
/// </list>
/// </summary>
public static class SignInLockoutPolicy
{
    /// <summary>How long the lockout count is remembered after the last lockout ended.</summary>
    public static readonly TimeSpan LockoutHistoryRetention = TimeSpan.FromDays(1);

    /// <summary>True when the lockout history has lapsed at <paramref name="nowUtc"/> (or there is none).</summary>
    public static bool HistoryHasLapsed(SignInLockoutState state, DateTime nowUtc)
        => state.LockoutEndUtc is not { } end || nowUtc >= end + LockoutHistoryRetention;

    /// <summary>True while <paramref name="nowUtc"/> is before the lockout end.</summary>
    public static bool IsLocked(SignInLockoutState state, DateTime nowUtc)
        => state.LockoutEndUtc is { } end && nowUtc < end;

    /// <summary>Time left in the lockout (zero when not locked).</summary>
    public static TimeSpan RemainingLockout(SignInLockoutState state, DateTime nowUtc)
        => IsLocked(state, nowUtc) ? state.LockoutEndUtc!.Value - nowUtc : TimeSpan.Zero;

    /// <summary>Records one failed sign-in at <paramref name="nowUtc"/> and returns the new state.</summary>
    public static SignInLockoutResult RecordFailure(SignInLockoutState state, DateTime nowUtc, SignInLockoutOptions options)
    {
        if (IsLocked(state, nowUtc))
            return new SignInLockoutResult(state, false, TimeSpan.Zero);

        // Forget old lockouts on the same rule as shadow states.
        if (state.LockoutEndUtc is not null && HistoryHasLapsed(state, nowUtc))
            state = state with { LockoutCount = 0, LockoutEndUtc = null };

        var windowStart = state.FailedSignInWindowStartUtc;
        var count = state.FailedSignInCount;
        if (windowStart is null || nowUtc >= windowStart.Value + options.CountingWindow || nowUtc < windowStart.Value)
        {
            windowStart = nowUtc;
            count = 0;
        }

        count++;
        if (count < options.AccountThreshold)
            return new SignInLockoutResult(
                state with { FailedSignInCount = count, FailedSignInWindowStartUtc = windowStart },
                false,
                TimeSpan.Zero);

        var length = LockoutLength(state.LockoutCount, options);
        var locked = new SignInLockoutState(
            FailedSignInCount: 0,
            FailedSignInWindowStartUtc: null,
            LockoutCount: state.LockoutCount == int.MaxValue ? int.MaxValue : state.LockoutCount + 1,
            LockoutEndUtc: nowUtc + length);
        return new SignInLockoutResult(locked, true, length);
    }

    /// <summary>
    /// Length of the next lockout when the account has already been locked <paramref name="previousLockouts"/>
    /// times: min(Base × Growth^previousLockouts, Max). Never overflows.
    /// </summary>
    public static TimeSpan LockoutLength(int previousLockouts, SignInLockoutOptions options)
    {
        var max = Math.Max(options.BaseLockoutSeconds, options.MaxLockoutSeconds);
        long seconds = options.BaseLockoutSeconds;
        for (var i = 0; i < previousLockouts && seconds < max && options.GrowthFactor > 1; i++)
            seconds *= options.GrowthFactor;

        return TimeSpan.FromSeconds(Math.Min(seconds, max));
    }
}
