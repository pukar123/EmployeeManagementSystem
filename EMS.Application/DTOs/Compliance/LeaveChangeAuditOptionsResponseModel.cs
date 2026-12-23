namespace EMS.Application.DTOs.Compliance;

/// <summary>B20 §6.1: the "Recorded by" and "Leave type" filter choices of the "Manual leave changes" view.</summary>
public sealed class LeaveChangeAuditOptionsResponseModel
{
    /// <summary>People who made a change in the dates (at most 100), by name.</summary>
    public List<ComplianceOptionResponseModel> People { get; set; } = [];

    public List<ComplianceOptionResponseModel> LeaveTypes { get; set; } = [];
}
