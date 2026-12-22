using System.Globalization;
using EMS.Domain.Enums;

namespace EMS.Application.Services.Leave;

/// <summary>
/// B19: stable messages for balance adjustments, manual openings, reversals and run voids. The API maps
/// <see cref="LeaveAccessMessages.Denied"/> to 403, messages containing "not found" to 404, the conflict messages
/// (<see cref="IsConflict"/>) to 409 and every other rule to 400 (<c>LeaveAdjustmentsController</c>,
/// <c>LeaveOperationsController</c>), so change them only together.
/// </summary>
public static class LeaveAdjustmentMessages
{
    /// <summary>Reasons are trimmed, then must be this long at least (requirements §4.1).</summary>
    public const int ReasonMinLength = 10;

    /// <summary>Reasons are trimmed, then may be this long at most.</summary>
    public const int ReasonMaxLength = 500;

    /// <summary>The largest single entry in days (requirements §4.2, N2).</summary>
    public const decimal MaxDays = 365.00m;

    /// <summary>The largest single entry in hours.</summary>
    public const decimal MaxHours = 3000.00m;

    // 409
    public const string BalanceConflict =
        "This leave balance changed while your change was saving. Nothing was saved. Please try again.";
    public const string VoidConflict =
        "Some leave balances changed while the void was saving. Nothing was saved. Please try again.";

    // 404
    public const string EmployeeNotFound = "Employee was not found.";
    public const string LeaveTypeNotFound = "Leave type was not found.";
    public const string EntryNotFound = "Entry was not found.";
    public const string RunNotFound = "Run was not found.";

    // 400: reason
    public const string ReasonRequired = "A reason is required.";
    public const string ReasonTooShort = "Please give a reason of at least 10 characters.";
    public const string ReasonTooLong = "The reason can be at most 500 characters.";

    // 400: amount
    public const string AmountZero = "The amount can't be zero.";
    public const string AmountDecimals = "Use at most 2 decimal places.";

    // 400: date
    public const string DateInFuture = "The date can't be in the future.";

    // 400: balance and employee
    public const string EmployeeArchived = "Restore the employee before changing their leave.";
    public const string LeaveTypeInactive = "This leave type is no longer active, so a new balance can't be started for it.";
    public const string HistoryNotComplete =
        "This balance's history is not complete yet, so it can't be changed here. Ask an admin to run the leave ledger check and backfill first.";
    public const string OwnBalance = "You can't change your own leave balance. Another leave administrator must do it.";

    // 400: reversal
    public const string CannotReverseReversal = "A reversal can't be reversed. Make a new adjustment instead.";
    public const string CannotReverseHistoryOpening =
        "The opening balance from the history setup can't be reversed. Make an adjustment instead.";
    public const string CannotReverseRunEntry =
        "Entries written by an accrual run or year reset can't be reversed one by one. Void the whole run instead.";
    public const string CannotReverseLeave =
        "Leave taken or given back can't be reversed here. Cancel the leave request instead.";
    public const string EntryInClosedYear =
        "This entry belongs to a leave year that has been closed by a year reset. Make an adjustment instead.";

    // 400: run void
    public const string RunBeforeLedger =
        "This run was recorded before the detailed leave history started, so it can't be voided. Correct the balances with adjustments.";
    public const string LeaveChangedSinceReset =
        "Leave has changed since this year reset (for example, leave was approved or a balance was adjusted), so it can no longer be voided safely. Correct individual balances with adjustments.";

    public static bool IsConflict(string message)
        => string.Equals(message, BalanceConflict, StringComparison.Ordinal)
           || string.Equals(message, VoidConflict, StringComparison.Ordinal);

    /// <summary>The largest single entry for the unit.</summary>
    public static decimal MaxAmount(LeaveUnit unit) => unit == LeaveUnit.Hours ? MaxHours : MaxDays;

    /// <summary>"An adjustment can be at most 365.00 days." or "... 3,000.00 hours."</summary>
    public static string AmountTooLarge(LeaveUnit unit)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"An adjustment can be at most {MaxAmount(unit):#,##0.00} {LeaveAmountText.UnitWord(unit)}.");

    /// <summary>"The date must be in the current leave year (from 1 January 2026). Earlier years are closed by the year reset."</summary>
    public static string DateBeforeLeaveYear(DateTime leaveYearStart)
        => $"The date must be in the current leave year (from {LeaveAmountText.Date(leaveYearStart)}). Earlier years are closed by the year reset.";

    /// <summary>Review C3: a reset for the next leave year has already run, so the year up to today is closed.</summary>
    public static string ClosedByEarlyReset(DateTime resetStart)
        => $"The year reset for the leave year starting {LeaveAmountText.Date(resetStart)} has already run, so the leave year before it is closed. Changes can be dated from {LeaveAmountText.Date(resetStart)}.";

    public static string DateBeforeHistory(DateTime historyStart)
        => $"The date can't be before this balance's history starts on {LeaveAmountText.Date(historyStart)}.";

    public static string DateBeforeStart(DateTime dateJoined)
        => $"The date can't be before the employee started on {LeaveAmountText.Date(dateJoined)}.";

    public static string NoBalanceYet(string leaveTypeName)
        => $"There is no {leaveTypeName} balance yet. Add an opening balance first.";

    public static string OpeningExists(DateTime addedOn)
        => $"This balance already has an opening balance for this leave year (added on {LeaveAmountText.Date(addedOn)}). Use an adjustment to change it, or reverse the opening first.";

    /// <summary>"This would leave the balance at -2.00 days. Confirm a negative balance to go ahead."</summary>
    public static string NegativeNotConfirmed(decimal balanceAfter, LeaveUnit unit)
        => $"This would leave the balance at {LeaveAmountText.Total(balanceAfter, unit)}. Confirm a negative balance to go ahead.";

    public static string AlreadyReversed(DateTime reversedOn)
        => $"This entry has already been reversed on {LeaveAmountText.Date(reversedOn)}.";

    public static string Saved(string what, string leaveTypeName, decimal balanceAfter, LeaveUnit unit)
        => $"{what} saved. {leaveTypeName} is now {LeaveAmountText.Total(balanceAfter, unit)}.";

    public static string RunAlreadyVoided(DateTime voidedOn)
        => $"This run was already voided on {LeaveAmountText.Date(voidedOn)}.";

    public static string AccrualClosedByReset(DateTime resetStart)
        => $"The leave year with this accrual has been closed by the year reset of {LeaveAmountText.Date(resetStart)}. Void that year reset first.";

    public static string LaterRunsFirst(IEnumerable<string> titles)
        => $"Void the later runs first: {string.Join("; ", titles)}.";

    /// <summary>"Voiding this run would leave 1 balance below zero. Confirm to go ahead."</summary>
    public static string VoidNegativeNotConfirmed(int balances)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"Voiding this run would leave {balances} {(balances == 1 ? "balance" : "balances")} below zero. Confirm to go ahead.");

    public static string AccrualVoided(string period)
        => $"Run voided. You can now run accrual for {period} again.";

    public static string YearResetVoided(DateTime leaveYearStart)
        => $"Year reset voided. You can now run the year reset for the leave year starting {LeaveAmountText.Date(leaveYearStart)} again.";

    /// <summary>"Accrual — Annual leave, 1–31 October 2026".</summary>
    public static string AccrualTitle(string leaveTypeName, string period) => $"Accrual — {leaveTypeName}, {period}";

    /// <summary>"Year reset — leave year starting 1 January 2027".</summary>
    public static string YearResetTitle(DateTime leaveYearStart)
        => $"Year reset — leave year starting {LeaveAmountText.Date(leaveYearStart)}";
}
