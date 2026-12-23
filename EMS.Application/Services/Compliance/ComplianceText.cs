using System.Globalization;

namespace EMS.Application.Services.Compliance;

/// <summary>B20: counts and times in words, built on the server so every screen says the same.</summary>
public static class ComplianceText
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>"1 employee", "0 employees", "3 leave types".</summary>
    public static string Count(int count, string singular, string plural)
        => string.Create(Invariant, $"{count} {(count == 1 ? singular : plural)}");

    /// <summary>"23 December 2026, 10:15 (UTC)".</summary>
    public static string When(DateTime utc) => utc.ToString("d MMMM yyyy, HH:mm", Invariant) + " (UTC)";

    /// <summary>A whole number for a title ("30").</summary>
    public static string Number(int value) => value.ToString(Invariant);

    /// <summary>A threshold for a title: "10" for 10.00, "2.5" for 2.50.</summary>
    public static string Number(decimal value) => value.ToString("0.##", Invariant);
}
