using Microsoft.Extensions.Options;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Application.Services.SignIn;

namespace Pukar.Usermanagement.Infrastructure.Services;

/// <summary>
/// Process-wide <see cref="ISignInAttemptStore"/> (singleton). One lock guards everything; every operation is a few
/// dictionary steps, so contention is negligible next to a password check.
/// <para>
/// Bounded memory: a tier-1 counter is removed once its window has passed and no attempt is running; each email key
/// holds at most <see cref="MaxAddressesPerEmail"/> addresses (the oldest is dropped); shadow states are capped at
/// <see cref="SignInLockoutOptions.ShadowMaxEntries"/> (the least recently changed is dropped) and expire after their
/// counting window and lockout, or <see cref="ShadowLockoutHistoryRetention"/> after their last lockout, so an unknown
/// email gets the same growing lockouts as a real account, and forgets them at the same time. Expired entries are removed
/// when touched and by a sweep at most every <see cref="SweepInterval"/>.
/// </para>
/// </summary>
public sealed class InMemorySignInAttemptStore : ISignInAttemptStore
{
    /// <summary>Most client addresses kept per email key.</summary>
    public const int MaxAddressesPerEmail = 64;

    /// <summary>How often a full sweep of expired entries may run (it runs during a call, never on a timer).</summary>
    public static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long a shadow state that has been locked keeps its lockout count after the lockout ends: the policy's
    /// <see cref="SignInLockoutPolicy.LockoutHistoryRetention"/>, the same rule real accounts follow.
    /// </summary>
    public static readonly TimeSpan ShadowLockoutHistoryRetention = SignInLockoutPolicy.LockoutHistoryRetention;

    private readonly object _gate = new();
    private readonly Dictionary<string, Dictionary<string, AddressCounter>> _counters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LinkedListNode<ShadowEntry>> _shadows = new(StringComparer.Ordinal);
    private readonly LinkedList<ShadowEntry> _shadowOrder = new();
    private readonly SignInLockoutOptions _options;
    private DateTime _lastSweepUtc = DateTime.MinValue;
    private long _nextSequence;

    public InMemorySignInAttemptStore(IOptions<SignInLockoutOptions> options)
    {
        _options = options.Value;
    }

    /// <summary>Tier-1 counters currently held (for tests and diagnostics).</summary>
    public int CounterCount
    {
        get
        {
            lock (_gate)
                return _counters.Values.Sum(addresses => addresses.Count);
        }
    }

    /// <summary>Shadow states currently held (for tests and diagnostics).</summary>
    public int ShadowCount
    {
        get
        {
            lock (_gate)
                return _shadows.Count;
        }
    }

    public bool TryReserve(string emailKey, string address, FixedWindowLimitOptions limit, DateTime nowUtc, out TimeSpan retryAfter)
    {
        lock (_gate)
        {
            SweepIfDue(nowUtc);
            var counter = GetOrAddCounter(emailKey, address, limit);
            ExpireWindow(counter, nowUtc);

            if (counter.Failures + counter.InFlight >= limit.PermitLimit)
            {
                var left = counter.WindowStartUtc is { } start ? start + counter.Window - nowUtc : counter.Window;
                retryAfter = left > TimeSpan.Zero ? left : TimeSpan.FromSeconds(1);
                return false;
            }

            counter.InFlight++;
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    public void RecordFailure(string emailKey, string address, FixedWindowLimitOptions limit, DateTime nowUtc)
    {
        lock (_gate)
        {
            var counter = GetOrAddCounter(emailKey, address, limit);
            ExpireWindow(counter, nowUtc);
            counter.InFlight = Math.Max(0, counter.InFlight - 1);
            counter.WindowStartUtc ??= nowUtc;
            counter.Failures++;
        }
    }

    public void Release(string emailKey, string address)
    {
        lock (_gate)
        {
            if (!_counters.TryGetValue(emailKey, out var addresses) || !addresses.TryGetValue(address, out var counter))
                return;

            counter.InFlight = Math.Max(0, counter.InFlight - 1);
            if (counter.InFlight == 0 && counter.Failures == 0)
                RemoveCounter(emailKey, addresses, address);
        }
    }

    public void ClearAddress(string emailKey, string address)
    {
        lock (_gate)
        {
            if (_counters.TryGetValue(emailKey, out var addresses))
                RemoveCounter(emailKey, addresses, address);
        }
    }

    public void ClearEmail(string emailKey)
    {
        lock (_gate)
        {
            _counters.Remove(emailKey);
            RemoveShadow(emailKey);
        }
    }

    public SignInLockoutState GetShadowState(string emailKey, DateTime nowUtc)
    {
        lock (_gate)
        {
            SweepIfDue(nowUtc);
            if (!_shadows.TryGetValue(emailKey, out var node))
                return SignInLockoutState.Empty;

            if (IsExpired(node.Value.State, nowUtc))
            {
                RemoveShadow(emailKey);
                return SignInLockoutState.Empty;
            }

            return node.Value.State;
        }
    }

    public SignInLockoutResult RecordShadowFailure(string emailKey, DateTime nowUtc)
    {
        lock (_gate)
        {
            SweepIfDue(nowUtc);
            var current = SignInLockoutState.Empty;
            if (_shadows.TryGetValue(emailKey, out var node))
            {
                if (!IsExpired(node.Value.State, nowUtc))
                    current = node.Value.State;
                RemoveShadow(emailKey);
            }

            var result = SignInLockoutPolicy.RecordFailure(current, nowUtc, _options);
            _shadows[emailKey] = _shadowOrder.AddLast(new ShadowEntry(emailKey, result.State));

            while (_shadows.Count > Math.Max(1, _options.ShadowMaxEntries) && _shadowOrder.First is { } oldest)
                RemoveShadow(oldest.Value.EmailKey);

            return result;
        }
    }

    private AddressCounter GetOrAddCounter(string emailKey, string address, FixedWindowLimitOptions limit)
    {
        if (!_counters.TryGetValue(emailKey, out var addresses))
        {
            addresses = new Dictionary<string, AddressCounter>(StringComparer.Ordinal);
            _counters[emailKey] = addresses;
        }

        if (addresses.TryGetValue(address, out var counter))
            return counter;

        if (addresses.Count >= MaxAddressesPerEmail)
        {
            var oldest = addresses.MinBy(pair => pair.Value.Sequence).Key;
            addresses.Remove(oldest);
        }

        counter = new AddressCounter(limit.Window, _nextSequence++);
        addresses[address] = counter;
        return counter;
    }

    private void RemoveCounter(string emailKey, Dictionary<string, AddressCounter> addresses, string address)
    {
        addresses.Remove(address);
        if (addresses.Count == 0)
            _counters.Remove(emailKey);
    }

    private void RemoveShadow(string emailKey)
    {
        if (_shadows.Remove(emailKey, out var node))
            _shadowOrder.Remove(node);
    }

    private static void ExpireWindow(AddressCounter counter, DateTime nowUtc)
    {
        if (counter.WindowStartUtc is { } start && (nowUtc >= start + counter.Window || nowUtc < start))
        {
            counter.WindowStartUtc = null;
            counter.Failures = 0;
        }
    }

    private bool IsExpired(SignInLockoutState state, DateTime nowUtc)
    {
        var keepUntil = DateTime.MinValue;
        if (state.FailedSignInWindowStartUtc is { } windowStart)
            keepUntil = windowStart + _options.CountingWindow;
        if (state.LockoutEndUtc is { } lockoutEnd)
        {
            var lockoutKeep = state.LockoutCount > 0 ? lockoutEnd + ShadowLockoutHistoryRetention : lockoutEnd;
            if (lockoutKeep > keepUntil)
                keepUntil = lockoutKeep;
        }

        return nowUtc >= keepUntil;
    }

    private void SweepIfDue(DateTime nowUtc)
    {
        if (nowUtc - _lastSweepUtc < SweepInterval && nowUtc >= _lastSweepUtc)
            return;

        _lastSweepUtc = nowUtc;

        foreach (var (emailKey, addresses) in _counters.ToList())
        {
            foreach (var (address, counter) in addresses.ToList())
            {
                ExpireWindow(counter, nowUtc);
                if (counter.Failures == 0 && counter.InFlight == 0)
                    addresses.Remove(address);
            }

            if (addresses.Count == 0)
                _counters.Remove(emailKey);
        }

        foreach (var entry in _shadowOrder.ToList())
        {
            if (IsExpired(entry.State, nowUtc))
                RemoveShadow(entry.EmailKey);
        }
    }

    private sealed class AddressCounter
    {
        public AddressCounter(TimeSpan window, long sequence)
        {
            Window = window;
            Sequence = sequence;
        }

        public TimeSpan Window { get; }

        public long Sequence { get; }

        public int Failures { get; set; }

        public DateTime? WindowStartUtc { get; set; }

        public int InFlight { get; set; }
    }

    private sealed record ShadowEntry(string EmailKey, SignInLockoutState State);
}
