namespace EMS.Application.DTOs.Leave;

/// <summary>
/// B19: what the Adjust dialog needs for one employee and leave type: the current balance and leave year, the limits
/// for the form, whether a change or an opening is allowed, and the manual changes made so far (newest first).
/// </summary>
public class LeaveBalanceAdjustmentsResponseModel
{
    public string EmployeeName { get; set; } = string.Empty;
    public string LeaveTypeName { get; set; } = string.Empty;

    /// <summary>"hours" or "days".</summary>
    public string UnitLabel { get; set; } = string.Empty;

    public bool HasBalance { get; set; }
    public decimal CurrentBalance { get; set; }
    public string CurrentBalanceText { get; set; } = string.Empty;

    /// <summary>For example "1 January – 31 December 2026".</summary>
    public string LeaveYearLabel { get; set; } = string.Empty;

    /// <summary>The earliest effective date allowed.</summary>
    public DateOnly EarliestDate { get; set; }

    /// <summary>The latest effective date allowed (today).</summary>
    public DateOnly LatestDate { get; set; }

    /// <summary>The largest single entry in the leave type's unit.</summary>
    public decimal MaxAmount { get; set; }

    public bool CanAddOpening { get; set; }
    public string? CannotAddOpeningReason { get; set; }
    public bool CanChange { get; set; }
    public string? CannotChangeReason { get; set; }

    public List<LeaveBalanceAdjustmentItemResponseModel> Items { get; set; } = [];
}
