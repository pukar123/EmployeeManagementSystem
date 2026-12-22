namespace EMS.Application.DTOs.Leave;

/// <summary>B19: void an accrual run or year reset.</summary>
public class VoidLeaveRunRequestModel
{
    /// <summary>Why the run is voided (10 to 500 characters after trimming). Employees see it on their reversed lines.</summary>
    public string? Reason { get; set; }

    /// <summary>Must be true when the void would leave any balance below zero.</summary>
    public bool AllowNegativeBalance { get; set; }
}
