namespace EMS.Application.DTOs.Leave;

/// <summary>
/// Result of <c>GET /api/LeaveLedger/consistency</c> (B17): every balance whose stored available amount differs from
/// the sum of its ledger entries, at most 500 of them.
/// </summary>
public class LeaveLedgerConsistencyReportResponseModel : LeaveLedgerConsistencySummaryResponseModel
{
    /// <summary>True when more than 500 balances differ and only the first 500 are listed.</summary>
    public bool ItemsTruncated { get; set; }

    public IReadOnlyList<LeaveLedgerConsistencyItemResponseModel> Items { get; set; } = [];
}
