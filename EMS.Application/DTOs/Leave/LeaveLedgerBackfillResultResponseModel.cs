namespace EMS.Application.DTOs.Leave;

/// <summary>Result of <c>POST /api/LeaveLedger/backfill</c> (B17).</summary>
public class LeaveLedgerBackfillResultResponseModel
{
    public bool DryRun { get; set; }
    public int BalancesExamined { get; set; }

    /// <summary>Opening entries created (or, on a dry run, that would be created).</summary>
    public int OpeningEntriesCreated { get; set; }

    /// <summary>Balances that already had an opening entry.</summary>
    public int AlreadyHadOpening { get; set; }

    /// <summary>Balances whose entries already explain the stored amount (created under the ledger).</summary>
    public int NotNeeded { get; set; }

    /// <summary>Balances that match the old doubling pattern and were not accepted: no opening was written.</summary>
    public IReadOnlyList<LeaveLedgerFlaggedBalanceResponseModel> FlaggedSkipped { get; set; } = [];

    /// <summary>Balances that match the old doubling pattern and were accepted by id.</summary>
    public IReadOnlyList<LeaveLedgerFlaggedBalanceResponseModel> FlaggedAccepted { get; set; } = [];

    /// <summary>The consistency check after a real run (null on a dry run).</summary>
    public LeaveLedgerConsistencySummaryResponseModel? ConsistencyAfter { get; set; }
}
