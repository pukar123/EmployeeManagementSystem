using EMS.Domain.Enums;
using Pukar.Shared;

namespace EMS.Application.Services.Leave;

/// <summary>
/// B19: the input rules shared by manual openings, adjustments, reversals and run voids (requirements §4.1 and §4.2).
/// Pure functions, so they are easy to test; each throws a <see cref="BusinessRuleException"/> (400) when a rule is broken.
/// </summary>
public static class LeaveAdjustmentRules
{
    /// <summary>
    /// The reason, trimmed (leading and trailing white space, including line breaks; line breaks inside are kept), when
    /// it is 10 to 500 characters long.
    /// </summary>
    public static string NormaliseReason(string? reason)
    {
        var trimmed = reason?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
            throw new BusinessRuleException(LeaveAdjustmentMessages.ReasonRequired);
        if (trimmed.Length < LeaveAdjustmentMessages.ReasonMinLength)
            throw new BusinessRuleException(LeaveAdjustmentMessages.ReasonTooShort);
        if (trimmed.Length > LeaveAdjustmentMessages.ReasonMaxLength)
            throw new BusinessRuleException(LeaveAdjustmentMessages.ReasonTooLong);

        return trimmed;
    }

    /// <summary>Not zero, at most 2 decimal places (refused, never rounded), and at most the unit's maximum in size.</summary>
    public static void ValidateAmount(decimal amount, LeaveUnit unit)
    {
        if (amount == 0m)
            throw new BusinessRuleException(LeaveAdjustmentMessages.AmountZero);
        if (decimal.Round(amount, 2) != amount)
            throw new BusinessRuleException(LeaveAdjustmentMessages.AmountDecimals);
        if (Math.Abs(amount) > LeaveAdjustmentMessages.MaxAmount(unit))
            throw new BusinessRuleException(LeaveAdjustmentMessages.AmountTooLarge(unit));
    }

    /// <summary>
    /// The start of the current leave year: the B18 calendar's year containing today, from the organisation's live
    /// year-reset starts (calendar years when none is recorded). When today is before the first recorded reset (a reset
    /// run ahead of time), the first reset's start, so every earlier date is refused as closed.
    /// </summary>
    public static DateTime CurrentLeaveYearStart(IEnumerable<DateTime> liveResetStarts, DateTime today)
    {
        var calendar = new LeaveYearCalendar(liveResetStarts);
        return calendar.YearContaining(today)?.Start ?? calendar.FirstResetStart!.Value;
    }

    /// <summary>The current leave year as a period (see <see cref="CurrentLeaveYearStart"/>).</summary>
    public static LeaveAccrualPeriod CurrentLeaveYear(IEnumerable<DateTime> liveResetStarts, DateTime today)
    {
        var calendar = new LeaveYearCalendar(liveResetStarts);
        if (calendar.YearContaining(today) is { } year)
            return year;

        var start = calendar.FirstResetStart!.Value;
        return new LeaveAccrualPeriod(start, start.AddYears(1).AddDays(-1));
    }

    /// <summary>The earliest effective date allowed: the latest of the leave-year start, the history start and the start date.</summary>
    public static DateTime EarliestDate(DateTime leaveYearStart, DateTime? historyStart, DateTime dateJoined)
    {
        var earliest = leaveYearStart.Date;
        if (historyStart.HasValue && historyStart.Value.Date > earliest)
            earliest = historyStart.Value.Date;
        if (dateJoined.Date > earliest)
            earliest = dateJoined.Date;
        return earliest;
    }

    /// <summary>
    /// The effective date's rules, in order (requirements §4.3): not in the future, in the current leave year, not
    /// before the balance's history starts, not before the employee started.
    /// </summary>
    public static void ValidateEffectiveDate(
        DateTime effectiveDate,
        DateTime today,
        DateTime leaveYearStart,
        DateTime? historyStart,
        DateTime dateJoined)
    {
        var date = effectiveDate.Date;
        if (date > today.Date)
            throw new BusinessRuleException(LeaveAdjustmentMessages.DateInFuture);
        if (date < leaveYearStart.Date)
            throw new BusinessRuleException(LeaveAdjustmentMessages.DateBeforeLeaveYear(leaveYearStart.Date));
        if (historyStart.HasValue && date < historyStart.Value.Date)
            throw new BusinessRuleException(LeaveAdjustmentMessages.DateBeforeHistory(historyStart.Value.Date));
        if (date < dateJoined.Date)
            throw new BusinessRuleException(LeaveAdjustmentMessages.DateBeforeStart(dateJoined.Date));
    }

    /// <summary>A result below zero needs the caller's confirmation; exactly zero does not.</summary>
    public static void EnsureNegativeConfirmed(decimal balanceAfter, bool allowNegativeBalance, LeaveUnit unit)
    {
        if (balanceAfter < 0 && !allowNegativeBalance)
            throw new BusinessRuleException(LeaveAdjustmentMessages.NegativeNotConfirmed(balanceAfter, unit));
    }
}
