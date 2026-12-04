using System.Globalization;

namespace EMS.Application.Services.Leave;

/// <summary>
/// Stable messages for accrual runs and leave-year resets (B12). The API maps the 409 ones by exact match, so change
/// them only together with <c>LeaveOperationsController</c>.
/// </summary>
public static class LeaveAccrualMessages
{
    // 409
    public const string BalanceConflict =
        "One or more leave balances were changed by someone else while this run was saving. Nothing was saved. Please run it again.";
    public const string AccrualRunCollision =
        "Another accrual run for this period finished at the same moment. Nothing was changed by this request. Run it again to see the result.";
    public const string YearResetRunCollision =
        "Another leave-year reset for this date finished at the same moment. Nothing was changed by this request.";

    // 400
    public const string NoActiveRules = "No active leave policy rules found for accrual run.";

    // 200 (in the result)
    public const string AccrualCompleted = "Accrual completed; balances were updated.";

    public static bool IsConflict(string message)
        => string.Equals(message, BalanceConflict, StringComparison.Ordinal)
           || string.Equals(message, AccrualRunCollision, StringComparison.Ordinal)
           || string.Equals(message, YearResetRunCollision, StringComparison.Ordinal);

    /// <summary>e.g. "Already accrued for 1–30 November 2026; no balances were changed."</summary>
    public static string AlreadyAccrued(string periods)
        => $"Already accrued for {periods}; no balances were changed.";

    /// <summary>Some leave types were accrued and others had already been accrued for an overlapping period.</summary>
    public static string PartlyAccrued(string alreadyAccruedPeriods)
        => $"Accrual completed for the other leave types. Already accrued for {alreadyAccruedPeriods}; those balances were not changed.";

    /// <summary>
    /// B17: the current period was already accrued, but people who started or returned since were caught up, e.g.
    /// "Already accrued for 1–30 November 2026. 1 employee(s) who started or returned since were accrued for 1–30 November 2026."
    /// </summary>
    public static string AlreadyAccruedWithCatchUp(string periods, int employeesCaughtUp, string catchUpPeriods)
        => $"Already accrued for {periods}.{CatchUpSentence(employeesCaughtUp, catchUpPeriods)}";

    /// <summary>B17: the catch-up sentence appended to the other accrual messages, with a leading space.</summary>
    public static string CatchUpSentence(int employeesCaughtUp, string catchUpPeriods)
        => string.Create(
            CultureInfo.InvariantCulture,
            $" {employeesCaughtUp} employee(s) who started or returned since were accrued for {catchUpPeriods}.");

    /// <summary>e.g. "The leave year starting 1 July 2027 has already been reset; no balances were changed."</summary>
    public static string AlreadyReset(DateTime leaveYearStart)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"The leave year starting {leaveYearStart:d MMMM yyyy} has already been reset; no balances were changed.");

    /// <summary>e.g. "Leave year starting 1 July 2027 has been reset."</summary>
    public static string YearResetCompleted(DateTime leaveYearStart)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"The leave year starting {leaveYearStart:d MMMM yyyy} has been reset.");

    /// <summary>
    /// B17 review C6 (400): the reset waits until balances that still look doubled by the old reset bug are corrected
    /// or accepted with the ledger backfill.
    /// </summary>
    public static string DoubledBalancesNotReviewed(IReadOnlyCollection<int> balanceIds)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"The leave-year reset was not run: {balanceIds.Count} leave balance(s) still look doubled by the old year reset (balance ids {string.Join(", ", balanceIds)}). Correct them or accept them with the leave ledger backfill first; see docs/leave-ledger-backfill.md. No balances were changed.");

    /// <summary>G1: a reset with a later start already exists.</summary>
    public static string LaterYearAlreadyReset(DateTime laterStart)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"A later leave year (starting {laterStart:d MMM yyyy}) has already been reset for this organisation.");

    /// <summary>G2: accrual dated before the start of the latest reset leave year.</summary>
    public static string AccrualBeforeLatestReset(DateTime asOfDate, DateTime latestResetStart)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"Accrual as of {asOfDate:d MMM yyyy} is in a leave year that has already been reset (new year started {latestResetStart:d MMM yyyy}).");
}
