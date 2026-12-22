namespace EMS.Application.DTOs.Leave;

/// <summary>B19: the result of a manual opening, adjustment or reversal.</summary>
public class LeaveBalanceChangeResultResponseModel
{
    /// <summary>For example "Adjustment saved. Annual leave is now 83.60 hours."</summary>
    public string Message { get; set; } = string.Empty;

    public decimal BalanceBefore { get; set; }
    public string BalanceBeforeText { get; set; } = string.Empty;
    public decimal BalanceAfter { get; set; }
    public string BalanceAfterText { get; set; } = string.Empty;
}
