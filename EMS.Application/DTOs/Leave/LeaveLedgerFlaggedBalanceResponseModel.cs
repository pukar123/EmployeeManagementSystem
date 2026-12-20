namespace EMS.Application.DTOs.Leave;

/// <summary>A balance that matches the old year-reset doubling pattern (opening equals carry forward), B17.</summary>
public class LeaveLedgerFlaggedBalanceResponseModel
{
    public int BalanceId { get; set; }
    public int OrganizationId { get; set; }
    public string EmployeeNumber { get; set; } = string.Empty;
    public string EmployeeName { get; set; } = string.Empty;
    public string LeaveTypeName { get; set; } = string.Empty;
    public decimal OpeningBalance { get; set; }
    public decimal CarryForwardAmount { get; set; }

    /// <summary>The available amount as stored.</summary>
    public decimal AvailableNow { get; set; }

    /// <summary>The available amount if the doubled opening were corrected to 0.</summary>
    public decimal AvailableIfCorrected { get; set; }
}
