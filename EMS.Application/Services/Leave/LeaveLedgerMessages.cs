using System.Globalization;

namespace EMS.Application.Services.Leave;

/// <summary>
/// Stable messages and notes for the leave ledger (B17). The API maps <see cref="BackfillConflict"/> to a 409 by exact
/// match, so change it only together with <c>LeaveLedgerController</c>.
/// </summary>
public static class LeaveLedgerMessages
{
    // 409
    public const string BackfillConflict =
        "Some leave balances changed while the backfill was saving. Nothing was saved. Please run it again.";

    // 400
    public const string InvalidOrganizationId = "Organization id must be greater than zero.";

    /// <summary>The note on the opening entry of a flagged balance the admin accepted as correct.</summary>
    public const string FlaggedAcceptedNote =
        "Reviewed: matched the old year-reset doubling pattern and accepted as correct.";

    // Consistency problems.
    public const string ProblemNoOpeningEntry = "NoOpeningEntry";
    public const string ProblemDifference = "Difference";

    public static bool IsConflict(string message)
        => string.Equals(message, BackfillConflict, StringComparison.Ordinal);

    /// <summary>e.g. "Only 1.00 of 3.00 could be restored because ...".</summary>
    public static string PartialRefundNote(decimal restored, decimal requested)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"Only {restored:0.00} of {requested:0.00} could be restored because the balance's used amount was lower (for example after a year reset).");
}
