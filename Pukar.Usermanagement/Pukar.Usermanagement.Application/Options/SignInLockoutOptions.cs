namespace Pukar.Usermanagement.Application.Options;

/// <summary>
/// Account lockout after repeated failed sign-ins (section <c>SignInLockout</c>, B13).
/// Failed sign-ins for one account are counted across all addresses in a counting window; reaching
/// <see cref="AccountThreshold"/> locks new password sign-ins for a short, growing, capped time.
/// Emails with no active account get the same treatment from an in-memory "shadow" state, so the
/// answers never show whether an account exists.
/// </summary>
public sealed class SignInLockoutOptions
{
    public const string SectionName = "SignInLockout";

    /// <summary>Highest allowed <see cref="MaxLockoutSeconds"/> (one day).</summary>
    public const int MaxLockoutSecondsLimit = 86_400;

    /// <summary>Highest allowed <see cref="GrowthFactor"/>.</summary>
    public const int MaxGrowthFactor = 10;

    /// <summary>Lowest allowed <see cref="ShadowMaxEntries"/>.</summary>
    public const int MinShadowMaxEntries = 100;

    /// <summary>Account (and shadow) lockout on or off.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Failed sign-ins in one counting window that lock the account. At least 2.</summary>
    public int AccountThreshold { get; set; } = 15;

    /// <summary>Length of the counting window in seconds, starting at its first failure. At least 1.</summary>
    public int CountingWindowSeconds { get; set; } = 900;

    /// <summary>Length of the first lockout in seconds. At least 1.</summary>
    public int BaseLockoutSeconds { get; set; } = 60;

    /// <summary>Each further lockout is this many times longer (1 = no growth). 1 to 10.</summary>
    public int GrowthFactor { get; set; } = 2;

    /// <summary>Cap on any lockout in seconds. At least <see cref="BaseLockoutSeconds"/> and at most one day.</summary>
    public int MaxLockoutSeconds { get; set; } = 900;

    /// <summary>Most shadow states (emails with no active account) kept in memory; the oldest are dropped first.</summary>
    public int ShadowMaxEntries { get; set; } = 10_000;

    public TimeSpan CountingWindow => TimeSpan.FromSeconds(CountingWindowSeconds);
}
