namespace EMS.Application.DTOs.Compliance;

/// <summary>B20 §6.1: <c>GET /api/Compliance/leave-changes</c>. Dates are UTC dates and inclusive by recorded date.</summary>
public sealed class LeaveChangeAuditQueryModel
{
    public int OrganizationId { get; set; }

    /// <summary>Default: today − 30 days.</summary>
    public DateTime? From { get; set; }

    /// <summary>Default: today. Never later than today.</summary>
    public DateTime? To { get; set; }

    /// <summary>all (default), manual, opening, adjustment, reversal or void.</summary>
    public string? Kind { get; set; }

    public int? LeaveTypeId { get; set; }

    /// <summary>Who made the change: a value from the options list (wiring only, never shown).</summary>
    public int? RecordedByUserId { get; set; }

    /// <summary>2 to 100 characters: first name, last name, "first last" or employee number. Leaves out run voids.</summary>
    public string? EmployeeSearch { get; set; }

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 50;
}
