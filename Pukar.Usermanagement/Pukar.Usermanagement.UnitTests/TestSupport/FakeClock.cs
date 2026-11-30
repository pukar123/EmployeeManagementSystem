namespace Pukar.Usermanagement.UnitTests.TestSupport;

/// <summary>A clock the test moves by hand, so windows and lockouts are checked without sleeping.</summary>
internal sealed class FakeClock : TimeProvider
{
    private readonly object _gate = new();
    private DateTimeOffset _now;

    public FakeClock(DateTimeOffset? start = null)
    {
        _now = start ?? new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
    }

    public DateTime UtcNow => GetUtcNow().UtcDateTime;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
            return _now;
    }

    public void Advance(TimeSpan by)
    {
        lock (_gate)
            _now += by;
    }
}
