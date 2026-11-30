namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// A clock the test moves by hand (B13). Registered as the host's <see cref="TimeProvider"/>, so sign-in windows and
/// lockouts can be checked without sleeping. Safe to read from request threads.
/// </summary>
internal sealed class FakeClock : TimeProvider
{
    private readonly object _gate = new();
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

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
