using System.Globalization;
using EMS.Domain.Enums;

namespace EMS.Application.Services.Leave;

/// <summary>
/// The dates an accrual run or a leave-year reset covers (B12, requirements 3.1). Both dates are inclusive and have no
/// time part.
/// </summary>
public readonly record struct LeaveAccrualPeriod(DateTime Start, DateTime End)
{
    /// <summary>
    /// The period an accrual as of <paramref name="asOfDate"/> belongs to. Monthly and PayCycle use the calendar month
    /// (EMS has no pay calendar yet); Yearly uses the calendar year (EMS has no stored leave-year start yet).
    /// </summary>
    public static LeaveAccrualPeriod ForAccrual(AccrualFrequency frequency, DateTime asOfDate)
    {
        var date = asOfDate.Date;
        if (frequency == AccrualFrequency.Yearly)
        {
            var yearStart = new DateTime(date.Year, 1, 1, 0, 0, 0, date.Kind);
            return new LeaveAccrualPeriod(yearStart, yearStart.AddYears(1).AddDays(-1));
        }

        var monthStart = new DateTime(date.Year, date.Month, 1, 0, 0, 0, date.Kind);
        return new LeaveAccrualPeriod(monthStart, monthStart.AddMonths(1).AddDays(-1));
    }

    /// <summary>A leave year: from its start date to the day before the same date a year later.</summary>
    public static LeaveAccrualPeriod ForYearReset(DateTime leaveYearStartDate)
    {
        var start = leaveYearStartDate.Date;
        return new LeaveAccrualPeriod(start, start.AddYears(1).AddDays(-1));
    }

    /// <summary>True when the two periods share at least one day.</summary>
    public bool Overlaps(DateTime otherStart, DateTime otherEnd)
        => otherStart.Date <= End.Date && otherEnd.Date >= Start.Date;

    /// <summary>
    /// The period in words, for messages: "1–30 November 2026", "1 January–31 December 2027" or
    /// "1 July 2027–30 June 2028".
    /// </summary>
    public string Describe()
    {
        var culture = CultureInfo.InvariantCulture;
        if (Start.Year == End.Year && Start.Month == End.Month)
            return string.Create(culture, $"{Start.Day}–{End.Day} {End:MMMM yyyy}");

        if (Start.Year == End.Year)
            return string.Create(culture, $"{Start:d MMMM}–{End:d MMMM yyyy}");

        return string.Create(culture, $"{Start:d MMMM yyyy}–{End:d MMMM yyyy}");
    }
}
