namespace EMS.Application.DTOs.Leave;

/// <summary>
/// B19: a manual opening or an adjustment (the route says which). The unit is always the leave type's; the server
/// trims and checks the reason.
/// </summary>
public class CreateLeaveBalanceAdjustmentRequestModel
{
    /// <summary>Signed amount: positive adds leave, negative removes it. Not 0, at most 2 decimal places.</summary>
    public decimal Amount { get; set; }

    /// <summary>The date the change applies from (in the current leave year, not in the future).</summary>
    public DateOnly EffectiveDate { get; set; }

    /// <summary>Why the change is made (10 to 500 characters after trimming). The employee can see it.</summary>
    public string? Reason { get; set; }

    /// <summary>Must be true when the change would leave the balance below zero.</summary>
    public bool AllowNegativeBalance { get; set; }
}
