using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Application.Services.SignIn;

namespace Pukar.Usermanagement.UnitTests.Application.SignIn;

/// <summary>B13 U1–U4: the account lockout rules, with no I/O.</summary>
[TestFixture]
public sealed class SignInLockoutPolicyTests
{
    private static readonly DateTime Start = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
    private static readonly SignInLockoutOptions Defaults = new();

    [Test]
    public void B13_U1_FourteenFailuresDoNotLock_TheFifteenthLocksForTheBaseLength()
    {
        var state = SignInLockoutState.Empty;
        for (var i = 0; i < 14; i++)
        {
            var result = SignInLockoutPolicy.RecordFailure(state, Start.AddSeconds(i), Defaults);
            Assert.That(result.LockoutStarted, Is.False, $"failure {i + 1} must not lock");
            state = result.State;
        }

        Assert.That(state.FailedSignInCount, Is.EqualTo(14));
        Assert.That(state.FailedSignInWindowStartUtc, Is.EqualTo(Start));

        var now = Start.AddSeconds(14);
        var fifteenth = SignInLockoutPolicy.RecordFailure(state, now, Defaults);

        Assert.Multiple(() =>
        {
            Assert.That(fifteenth.LockoutStarted, Is.True);
            Assert.That(fifteenth.LockoutLength, Is.EqualTo(TimeSpan.FromSeconds(60)));
            Assert.That(fifteenth.State.LockoutEndUtc, Is.EqualTo(now.AddSeconds(60)));
            Assert.That(fifteenth.State.LockoutCount, Is.EqualTo(1));
            Assert.That(fifteenth.State.FailedSignInCount, Is.EqualTo(0), "the window counter is reset");
            Assert.That(fifteenth.State.FailedSignInWindowStartUtc, Is.Null);
            Assert.That(SignInLockoutPolicy.IsLocked(fifteenth.State, now), Is.True);
        });
    }

    [Test]
    public void B13_U2_AFailureAfterTheWindowStartsANewWindow_AndOldFailuresNeverAddUp()
    {
        var state = RecordFailures(SignInLockoutState.Empty, 14, Start);
        var afterWindow = Start.AddSeconds(Defaults.CountingWindowSeconds);

        var next = SignInLockoutPolicy.RecordFailure(state, afterWindow, Defaults);

        Assert.That(next.LockoutStarted, Is.False);
        Assert.That(next.State.FailedSignInCount, Is.EqualTo(1));
        Assert.That(next.State.FailedSignInWindowStartUtc, Is.EqualTo(afterWindow));

        var second = RecordFailures(next.State, 13, afterWindow.AddSeconds(1));
        Assert.That(second.FailedSignInCount, Is.EqualTo(14));
        Assert.That(second.LockoutCount, Is.EqualTo(0), "14 + (window passes) + 14 never locks");
    }

    [Test]
    public void B13_U3_LockoutsGrowAndAreCapped()
    {
        var expected = new[] { 60, 120, 240, 480, 900, 900 };
        for (var previous = 0; previous < expected.Length; previous++)
            Assert.That(SignInLockoutPolicy.LockoutLength(previous, Defaults), Is.EqualTo(TimeSpan.FromSeconds(expected[previous])),
                $"lockout number {previous + 1}");

        var noGrowth = new SignInLockoutOptions { GrowthFactor = 1 };
        Assert.That(SignInLockoutPolicy.LockoutLength(5, noGrowth), Is.EqualTo(TimeSpan.FromSeconds(60)));
        Assert.That(SignInLockoutPolicy.LockoutLength(int.MaxValue, Defaults), Is.EqualTo(TimeSpan.FromSeconds(900)), "no overflow");
        var fastGrowth = new SignInLockoutOptions { GrowthFactor = 10, MaxLockoutSeconds = SignInLockoutOptions.MaxLockoutSecondsLimit };
        Assert.That(SignInLockoutPolicy.LockoutLength(int.MaxValue, fastGrowth), Is.EqualTo(TimeSpan.FromSeconds(86_400)));
    }

    [Test]
    public void B13_U3_TheNthLockoutUsesTheLockoutCountSinceTheLastSuccess()
    {
        var state = SignInLockoutState.Empty;
        var now = Start;
        var lengths = new List<double>();
        for (var lockout = 0; lockout < 6; lockout++)
        {
            SignInLockoutResult result;
            do
            {
                result = SignInLockoutPolicy.RecordFailure(state, now, Defaults);
                state = result.State;
                now = now.AddSeconds(1);
            }
            while (!result.LockoutStarted);

            lengths.Add(result.LockoutLength.TotalSeconds);
            now = state.LockoutEndUtc!.Value;
        }

        Assert.That(lengths, Is.EqualTo(new double[] { 60, 120, 240, 480, 900, 900 }));
        Assert.That(state.LockoutCount, Is.EqualTo(6));
    }

    [Test]
    public void B13_U4_LockedUntilTheEnd_AndAttemptsWhileLockedChangeNothing()
    {
        var locked = RecordFailures(SignInLockoutState.Empty, 15, Start);
        var end = locked.LockoutEndUtc!.Value;

        Assert.That(SignInLockoutPolicy.IsLocked(locked, end.AddSeconds(-1)), Is.True);
        Assert.That(SignInLockoutPolicy.RemainingLockout(locked, end.AddSeconds(-1)), Is.EqualTo(TimeSpan.FromSeconds(1)));
        Assert.That(SignInLockoutPolicy.IsLocked(locked, end), Is.False);
        Assert.That(SignInLockoutPolicy.RemainingLockout(locked, end), Is.EqualTo(TimeSpan.Zero));

        var whileLocked = SignInLockoutPolicy.RecordFailure(locked, end.AddSeconds(-10), Defaults);
        Assert.That(whileLocked.LockoutStarted, Is.False);
        Assert.That(whileLocked.State, Is.EqualTo(locked));
    }

    [Test]
    public void B13_R2_LockoutHistoryLapsesOneDayAfterTheLastLockoutEnded()
    {
        var first = RecordFailures(SignInLockoutState.Empty, 15, Start);
        var firstEnd = first.LockoutEndUtc!.Value;

        // Within a day of the lockout ending the history counts: the next lockout is twice as long.
        var withinADay = RecordFailures(first, 15, firstEnd + SignInLockoutPolicy.LockoutHistoryRetention - TimeSpan.FromMinutes(1));
        Assert.That(withinADay.LockoutCount, Is.EqualTo(2));
        Assert.That(withinADay.LockoutEndUtc - (firstEnd + SignInLockoutPolicy.LockoutHistoryRetention - TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(14)),
            Is.EqualTo(TimeSpan.FromSeconds(120)));

        // A day or more after the lockout ended the history is forgotten: the next lockout is the base length again.
        var afterADay = firstEnd + SignInLockoutPolicy.LockoutHistoryRetention;
        var lapsedFailure = SignInLockoutPolicy.RecordFailure(first, afterADay, Defaults);
        Assert.That(lapsedFailure.State.LockoutCount, Is.EqualTo(0));
        Assert.That(lapsedFailure.State.LockoutEndUtc, Is.Null);
        var relocked = RecordFailures(lapsedFailure.State, 14, afterADay.AddSeconds(1));
        Assert.That(relocked.LockoutCount, Is.EqualTo(1));
        Assert.That(relocked.LockoutEndUtc - afterADay.AddSeconds(14), Is.EqualTo(TimeSpan.FromSeconds(60)));
    }

    private static SignInLockoutState RecordFailures(SignInLockoutState state, int count, DateTime from)
    {
        for (var i = 0; i < count; i++)
            state = SignInLockoutPolicy.RecordFailure(state, from.AddSeconds(i), Defaults).State;
        return state;
    }
}
