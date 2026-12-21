namespace EMS.Application.DTOs.Leave;

/// <summary>A leave year the B18 explanation can show.</summary>
public class LeaveBalanceExplanationYearResponseModel
{
    /// <summary>What to send back as <c>leaveYear</c>: "current", "all", "before" or a leave-year start (yyyy-MM-dd).</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>For example "1 January – 31 December 2026 (this year)" or "All entries".</summary>
    public string Label { get; set; } = string.Empty;

    public bool IsCurrent { get; set; }
}
