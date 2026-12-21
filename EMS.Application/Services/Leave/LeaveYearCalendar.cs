namespace EMS.Application.Services.Leave;

/// <summary>
/// B18: works out leave years from what is recorded, using the same rule as the B17 catch-up (requirements §6.2). EMS
/// stores no leave-year start, so an organisation's recorded year resets are the boundaries: each reset starts a leave
/// year that runs to the day before the next reset. After the latest reset the years carry on a year at a time from
/// its start date. With no reset recorded, leave years are calendar years. Dates before the first recorded reset belong
/// to no leave year (the "Before …" option).
/// </summary>
public sealed class LeaveYearCalendar
{
    private readonly IReadOnlyList<DateTime> _resetStarts;

    /// <param name="resetStarts">The organisation's recorded year-reset start dates, in any order (duplicates allowed).</param>
    public LeaveYearCalendar(IEnumerable<DateTime> resetStarts)
    {
        _resetStarts = resetStarts.Select(x => x.Date).Distinct().OrderBy(x => x).ToList();
    }

    /// <summary>The first recorded reset start, or null when the organisation has none (calendar years).</summary>
    public DateTime? FirstResetStart => _resetStarts.Count == 0 ? null : _resetStarts[0];

    /// <summary>The leave year containing <paramref name="date"/>, or null when the date is before the first recorded reset.</summary>
    public LeaveAccrualPeriod? YearContaining(DateTime date)
    {
        var day = date.Date;
        if (_resetStarts.Count == 0)
        {
            var yearStart = new DateTime(day.Year, 1, 1, 0, 0, 0, day.Kind);
            return new LeaveAccrualPeriod(yearStart, yearStart.AddYears(1).AddDays(-1));
        }

        if (day < _resetStarts[0])
            return null;

        var index = _resetStarts.Count - 1;
        while (_resetStarts[index] > day)
            index--;

        var start = _resetStarts[index];
        if (index < _resetStarts.Count - 1)
            return new LeaveAccrualPeriod(start, _resetStarts[index + 1].AddDays(-1));

        // After the latest recorded reset: a year at a time from its start date.
        while (start.AddYears(1) <= day)
            start = start.AddYears(1);

        return new LeaveAccrualPeriod(start, start.AddYears(1).AddDays(-1));
    }
}
