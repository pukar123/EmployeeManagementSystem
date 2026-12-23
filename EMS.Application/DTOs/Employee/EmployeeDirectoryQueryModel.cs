using EMS.Domain.Enums;

namespace EMS.Application.DTOs.Employee;

public sealed class EmployeeDirectoryQueryModel
{
    public int OrganizationId { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
    public string? Search { get; set; }
    public EmploymentStatus? EmploymentStatus { get; set; }
    public int? DepartmentId { get; set; }
    public int? JobPositionId { get; set; }
    public int? ManagerId { get; set; }
    public int? SiteId { get; set; }
    /// <summary>linked, not_linked, or disabled (B20: disabled also lists logins that cannot be found)</summary>
    public string? LoginLinkStatus { get; set; }
    /// <summary>B20: "none" lists the employees the compliance check counts as having no current manager.</summary>
    public string? ManagerStatus { get; set; }
    /// <summary>B20: "current" lists only current employees (Active or Preboarding), as the compliance checks count them.</summary>
    public string? Scope { get; set; }
    public bool IsArchived { get; set; }
    public string SortBy { get; set; } = "name";
    public string SortDirection { get; set; } = "asc";
}
