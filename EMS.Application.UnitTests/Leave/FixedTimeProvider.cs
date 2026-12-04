namespace EMS.Application.UnitTests.Leave;

/// <summary>B17: a clock fixed at one instant, so catch-up "today" and backfill dates are known in a test.</summary>
internal sealed class FixedTimeProvider : TimeProvider
{
    private readonly DateTimeOffset _now;

    public FixedTimeProvider(DateTime utcNow)
    {
        _now = new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
    }

    public override DateTimeOffset GetUtcNow() => _now;
}
