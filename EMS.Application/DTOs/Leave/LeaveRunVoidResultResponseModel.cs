namespace EMS.Application.DTOs.Leave;

/// <summary>B19: the result of voiding a run.</summary>
public class LeaveRunVoidResultResponseModel
{
    /// <summary>For example "Run voided. You can now run accrual for 1–31 October 2026 again."</summary>
    public string Message { get; set; } = string.Empty;

    public int EntriesReversed { get; set; }
    public int BalancesUpdated { get; set; }
}
