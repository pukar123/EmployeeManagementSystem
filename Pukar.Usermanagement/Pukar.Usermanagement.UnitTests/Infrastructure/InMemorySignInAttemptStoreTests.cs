using Microsoft.Extensions.Options;
using Pukar.Usermanagement.Application.Helpers;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Application.Services.SignIn;
using Pukar.Usermanagement.Infrastructure.Services;

namespace Pukar.Usermanagement.UnitTests.Infrastructure;

/// <summary>B13 U11: the in-memory tier-1 counters and shadow states.</summary>
[TestFixture]
public sealed class InMemorySignInAttemptStoreTests
{
    private static readonly DateTime Start = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
    private static readonly FixedWindowLimitOptions Limit = FixedWindowLimitOptions.Of(3, 900);
    private static readonly string KeyE = AuthEmailKey.For("e@example.com")!;
    private static readonly string KeyF = AuthEmailKey.For("f@example.com")!;

    [Test]
    public void B13_U11_SuccessesNeverCount()
    {
        var store = NewStore();

        for (var i = 0; i < 10; i++)
        {
            Assert.That(store.TryReserve(KeyE, "a", Limit, Start, out _), Is.True, $"attempt {i + 1}");
            store.Release(KeyE, "a");
        }

        Assert.That(store.CounterCount, Is.EqualTo(0), "a released slot leaves nothing behind");
    }

    [Test]
    public void B13_U11_FailuresAreCountedPerEmailAndAddress_WithTheTimeLeftInTheWindow()
    {
        var store = NewStore();
        FailTimes(store, KeyE, "a", 3, Start);

        var refused = store.TryReserve(KeyE, "a", Limit, Start.AddSeconds(100), out var retryAfter);

        Assert.That(refused, Is.False);
        Assert.That(retryAfter, Is.EqualTo(TimeSpan.FromSeconds(800)));
        Assert.That(store.TryReserve(KeyE, "b", Limit, Start.AddSeconds(100), out _), Is.True, "another address is not affected");
        Assert.That(store.TryReserve(KeyF, "a", Limit, Start.AddSeconds(100), out _), Is.True, "another email is not affected");
    }

    [Test]
    public void B13_U11_RunningAttemptsHoldSlots_SoParallelAttemptsCannotPassTheLimit()
    {
        var store = NewStore();

        var results = Enumerable.Range(0, 10)
            .AsParallel()
            .Select(attempt => store.TryReserve(KeyE, "a", Limit, Start, out _))
            .ToList();

        Assert.That(results.Count(r => r), Is.EqualTo(3));
        store.Release(KeyE, "a");
        Assert.That(store.TryReserve(KeyE, "a", Limit, Start, out _), Is.True, "a released slot can be used again");
    }

    [Test]
    public void B13_U11_ClearEmailRemovesEveryAddressAndTheShadow_ClearAddressOnlyOne()
    {
        var store = NewStore();
        FailTimes(store, KeyE, "a", 3, Start);
        FailTimes(store, KeyE, "b", 3, Start);
        FailTimes(store, KeyF, "a", 3, Start);
        store.RecordShadowFailure(KeyE, Start);

        store.ClearAddress(KeyE, "a");
        Assert.That(store.TryReserve(KeyE, "a", Limit, Start, out _), Is.True);
        Assert.That(store.TryReserve(KeyE, "b", Limit, Start, out _), Is.False);

        store.ClearEmail(KeyE);
        Assert.That(store.TryReserve(KeyE, "b", Limit, Start, out _), Is.True);
        Assert.That(store.GetShadowState(KeyE, Start), Is.EqualTo(SignInLockoutState.Empty));
        Assert.That(store.TryReserve(KeyF, "a", Limit, Start, out _), Is.False, "other emails keep their counters");
    }

    [Test]
    public void B13_U11_EntriesExpireAfterTheirWindow_AndAreSwept()
    {
        var store = NewStore();
        FailTimes(store, KeyE, "a", 3, Start);
        store.RecordShadowFailure(KeyF, Start);

        var afterWindow = Start.AddSeconds(900);
        Assert.That(store.TryReserve(KeyE, "a", Limit, afterWindow, out _), Is.True, "a new window starts");
        store.Release(KeyE, "a");

        Assert.That(store.CounterCount, Is.EqualTo(0));
        Assert.That(store.ShadowCount, Is.EqualTo(0), "the sweep removed the shadow whose window has passed");
    }

    [Test]
    public void B13_U11_AnOverLongEmailHasNoKey()
    {
        var tooLong = new string('a', 321 - "@x.io".Length) + "@x.io";

        Assert.That(AuthEmailKey.For(tooLong), Is.Null);
        Assert.That(AuthEmailKey.For("  E@Example.COM "), Is.EqualTo(KeyE), "case and spaces give the same key");
    }

    [Test]
    public void B13_U11_EachEmailKeepsAtMost64Addresses_DroppingTheOldest()
    {
        var store = NewStore();
        for (var i = 0; i <= InMemorySignInAttemptStore.MaxAddressesPerEmail; i++)
            FailTimes(store, KeyE, $"10.0.0.{i}", 3, Start);

        Assert.That(store.CounterCount, Is.EqualTo(InMemorySignInAttemptStore.MaxAddressesPerEmail));
        Assert.That(store.TryReserve(KeyE, "10.0.0.0", Limit, Start, out _), Is.True, "the oldest address was dropped");
        Assert.That(store.TryReserve(KeyE, "10.0.0.64", Limit, Start, out _), Is.False, "the newest address is kept");
    }

    [Test]
    public void B13_U11_ShadowStatesAreCapped_DroppingTheOldest()
    {
        var store = NewStore(new SignInLockoutOptions { ShadowMaxEntries = SignInLockoutOptions.MinShadowMaxEntries });
        var keys = Enumerable.Range(0, SignInLockoutOptions.MinShadowMaxEntries + 1)
            .Select(i => AuthEmailKey.For($"shadow-{i}@example.com")!)
            .ToList();

        foreach (var key in keys)
            store.RecordShadowFailure(key, Start);

        Assert.That(store.ShadowCount, Is.EqualTo(SignInLockoutOptions.MinShadowMaxEntries));
        Assert.That(store.GetShadowState(keys[0], Start), Is.EqualTo(SignInLockoutState.Empty));
        Assert.That(store.GetShadowState(keys[^1], Start).FailedSignInCount, Is.EqualTo(1));
    }

    [Test]
    public void B13_U11_ShadowStateFollowsThePolicy_AndKeepsItsLockoutCountAfterTheLockout()
    {
        var options = new SignInLockoutOptions { AccountThreshold = 2 };
        var store = NewStore(options);

        store.RecordShadowFailure(KeyE, Start);
        var locked = store.RecordShadowFailure(KeyE, Start.AddSeconds(1));
        Assert.That(locked.LockoutStarted, Is.True);
        Assert.That(locked.LockoutLength, Is.EqualTo(TimeSpan.FromSeconds(60)));

        var afterLockout = Start.AddSeconds(61);
        Assert.That(store.GetShadowState(KeyE, afterLockout).LockoutCount, Is.EqualTo(1));
        store.RecordShadowFailure(KeyE, afterLockout);
        var second = store.RecordShadowFailure(KeyE, afterLockout.AddSeconds(1));
        Assert.That(second.LockoutLength, Is.EqualTo(TimeSpan.FromSeconds(120)), "the second lockout grows like a real account's");
    }

    private static InMemorySignInAttemptStore NewStore(SignInLockoutOptions? options = null)
        => new(Options.Create(options ?? new SignInLockoutOptions()));

    private static void FailTimes(InMemorySignInAttemptStore store, string key, string address, int count, DateTime nowUtc)
    {
        for (var i = 0; i < count; i++)
        {
            Assert.That(store.TryReserve(key, address, Limit, nowUtc, out _), Is.True);
            store.RecordFailure(key, address, Limit, nowUtc);
        }
    }
}
