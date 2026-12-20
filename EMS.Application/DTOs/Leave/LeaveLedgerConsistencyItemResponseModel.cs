namespace EMS.Application.DTOs.Leave;

/// <summary>One balance whose stored available amount differs from its ledger total (B17).</summary>
public class LeaveLedgerConsistencyItemResponseModel
{
    public int BalanceId { get; set; }
    public int OrganizationId { get; set; }
    public int EmployeeId { get; set; }
    public string EmployeeNumber { get; set; } = string.Empty;
    public string EmployeeName { get; set; } = string.Empty;
    public int LeaveTypeId { get; set; }
    public string LeaveTypeName { get; set; } = string.Empty;

    /// <summary>The stored available amount, rounded to 2 decimal places.</summary>
    public decimal StoredBalance { get; set; }

    /// <summary>The sum of the balance's ledger entries.</summary>
    public decimal LedgerTotal { get; set; }

    /// <summary>Stored minus ledger.</summary>
    public decimal Difference { get; set; }

    public bool HasOpeningEntry { get; set; }
    public bool LooksDoubledFromOldReset { get; set; }

    /// <summary>"NoOpeningEntry" (backfill not run for it, or skipped as flagged) or "Difference".</summary>
    public string Problem { get; set; } = string.Empty;
}
