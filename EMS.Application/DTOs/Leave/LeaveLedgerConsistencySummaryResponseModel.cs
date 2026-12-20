namespace EMS.Application.DTOs.Leave;

/// <summary>The counts of a leave ledger consistency check (B17).</summary>
public class LeaveLedgerConsistencySummaryResponseModel
{
    public DateTime CheckedAtUtc { get; set; }
    public int BalancesChecked { get; set; }
    public int BalancesMatching { get; set; }
    public int BalancesWithDifference { get; set; }
}
