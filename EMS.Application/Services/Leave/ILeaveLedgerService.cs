using EMS.Application.DTOs.Leave;

namespace EMS.Application.Services.Leave;

/// <summary>Admin operations on the leave ledger (B17): the consistency check and the opening-entry backfill.</summary>
public interface ILeaveLedgerService
{
    /// <summary>
    /// Compares every balance's stored available amount with the sum of its ledger entries (read only), for one
    /// organisation or all of them.
    /// </summary>
    Task<LeaveLedgerConsistencyReportResponseModel> CheckConsistencyAsync(
        int? organizationId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes one opening entry per balance that needs one (all in one save), or only reports what it would do when
    /// <see cref="LeaveLedgerBackfillRequestModel.DryRun"/> is true. Repeatable: balances already done are skipped.
    /// </summary>
    Task<LeaveLedgerBackfillResultResponseModel> BackfillAsync(
        LeaveLedgerBackfillRequestModel request,
        CancellationToken cancellationToken = default);
}
