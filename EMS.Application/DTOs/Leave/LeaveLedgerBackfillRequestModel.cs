namespace EMS.Application.DTOs.Leave;

/// <summary>Body of <c>POST /api/LeaveLedger/backfill</c> (B17).</summary>
public class LeaveLedgerBackfillRequestModel
{
    /// <summary>One organisation, or every organisation when null.</summary>
    public int? OrganizationId { get; set; }

    /// <summary>True (the default) only reports what would be done; nothing is written.</summary>
    public bool DryRun { get; set; } = true;

    /// <summary>Balance ids that match the old doubling pattern and were reviewed as correct.</summary>
    public List<int> AcceptFlaggedBalanceIds { get; set; } = [];
}
