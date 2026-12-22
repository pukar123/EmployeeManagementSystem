namespace EMS.Application.DTOs.Leave;

/// <summary>B19: a balance a void would take below zero, by name (never by id).</summary>
public class LeaveRunVoidNegativeExampleResponseModel
{
    public string EmployeeName { get; set; } = string.Empty;
    public string EmployeeNumber { get; set; } = string.Empty;
    public string LeaveTypeName { get; set; } = string.Empty;

    /// <summary>For example "-27.00 hours".</summary>
    public string BalanceAfterText { get; set; } = string.Empty;
}
