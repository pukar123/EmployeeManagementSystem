using System.Globalization;
using EMS.Domain.Enums;

namespace EMS.Application.Services.Leave;

/// <summary>
/// B18: the one place leave amounts and dates are turned into text for people. Amounts are shown at 2 decimals,
/// rounded half away from zero (display only; stored amounts are already 2 decimals), with the leave type's unit word.
/// </summary>
public static class LeaveAmountText
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>"hours" or "days".</summary>
    public static string UnitWord(LeaveUnit unit) => unit == LeaveUnit.Hours ? "hours" : "days";

    /// <summary>Rounded to 2 decimals, half away from zero.</summary>
    public static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>The size of an amount with its unit: "2.92 hours", "1.00 day" (singular only for exactly 1.00).</summary>
    public static string Size(decimal value, LeaveUnit unit) => WithUnit(Math.Abs(Round(value)), unit);

    /// <summary>A line amount with its sign: "+2.92 hours", "-16.00 hours", "+0.00 days".</summary>
    public static string Signed(decimal value, LeaveUnit unit)
    {
        var rounded = Round(value);
        return (rounded < 0 ? "-" : "+") + WithUnit(Math.Abs(rounded), unit);
    }

    /// <summary>A total, signed only when negative: "76.00 hours", "-2.00 days".</summary>
    public static string Total(decimal value, LeaveUnit unit) => WithUnit(Round(value), unit);

    /// <summary>"31 October 2026".</summary>
    public static string Date(DateTime value) => value.ToString("d MMMM yyyy", Invariant);

    /// <summary>"31 October 2026".</summary>
    public static string Date(DateOnly value) => value.ToString("d MMMM yyyy", Invariant);

    /// <summary>
    /// A date range as it reads after "from": "3 to 4 November 2026", "30 October to 2 November 2026" or
    /// "31 December 2026 to 2 January 2027".
    /// </summary>
    public static string FromTo(DateTime start, DateTime end)
    {
        if (start.Year == end.Year && start.Month == end.Month)
            return string.Create(Invariant, $"{start.Day} to {Date(end)}");

        if (start.Year == end.Year)
            return string.Create(Invariant, $"{start:d MMMM} to {Date(end)}");

        return string.Create(Invariant, $"{Date(start)} to {Date(end)}");
    }

    /// <summary>A leave year for a picker: "1 January – 31 December 2026" or "1 July 2026 – 30 June 2027".</summary>
    public static string YearRange(DateTime start, DateTime end)
    {
        if (start.Year == end.Year)
            return string.Create(Invariant, $"{start:d MMMM} – {Date(end)}");

        return string.Create(Invariant, $"{Date(start)} – {Date(end)}");
    }

    private static string WithUnit(decimal value, LeaveUnit unit)
    {
        var number = value.ToString("0.00", Invariant);
        if (Math.Abs(value) == 1m)
            return number + (unit == LeaveUnit.Hours ? " hour" : " day");

        return number + " " + UnitWord(unit);
    }
}
