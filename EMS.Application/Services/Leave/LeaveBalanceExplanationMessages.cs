using EMS.Domain.Enums;

namespace EMS.Application.Services.Leave;

/// <summary>
/// B18: messages for the balance explanation. The API maps "not found" to 404 and the other rule messages to 400
/// (<c>LeaveBalancesController</c>), and a denied caller gets <see cref="LeaveAccessMessages.Denied"/> (403).
/// </summary>
public static class LeaveBalanceExplanationMessages
{
    // 404
    public const string EmployeeNotFound = "Employee was not found.";
    public const string LeaveTypeNotFound = "Leave type was not found.";

    // 400
    public const string LeaveYearNotRecognised = "Leave year was not recognised.";

    // Leave-year options.
    public const string CurrentValue = "current";
    public const string AllValue = "all";
    public const string BeforeValue = "before";
    public const string AllLabel = "All entries";
    public const string ThisYearSuffix = " (this year)";

    // Brought-forward row.
    public const string BroughtForwardLabel = "Brought forward from earlier";

    public static string EarlierEntries(int count, decimal total, LeaveUnit unit)
        => $"Earlier entries ({count}) total {LeaveAmountText.Total(total, unit)}";

    public static string Before(DateTime firstResetStart) => $"Before {LeaveAmountText.Date(firstResetStart)}";

    public static string NoBalance(string leaveTypeName)
        => $"There is no {leaveTypeName} balance yet. It starts with the first accrual or opening balance.";

    public static string HistoryNotStarted(decimal balance, LeaveUnit unit, bool viewerIsEmployee)
        => viewerIsEmployee
            ? $"Your balance of {LeaveAmountText.Total(balance, unit)} is correct. The detailed history starts once your leave administrator finishes a one-off setup, so earlier changes are shown as one line for now."
            : $"This balance of {LeaveAmountText.Total(balance, unit)} is correct. The detailed history starts once a leave administrator finishes a one-off setup, so earlier changes are shown as one line for now.";

    /// <summary>
    /// The employee is asked to contact their leave administrator; anyone else (a manager or the leave administrator
    /// themselves) is pointed at the B17 consistency check, which lists the balance.
    /// </summary>
    public static string DoesNotAddUp(decimal ledgerTotal, decimal balance, LeaveUnit unit, bool viewerIsEmployee)
    {
        var totals = $"These entries add up to {LeaveAmountText.Total(ledgerTotal, unit)}, but the balance is {LeaveAmountText.Total(balance, unit)}.";
        return viewerIsEmployee
            ? $"{totals} Please ask your leave administrator to check it."
            : $"{totals} The leave ledger consistency check lists this balance so it can be reviewed.";
    }
}
