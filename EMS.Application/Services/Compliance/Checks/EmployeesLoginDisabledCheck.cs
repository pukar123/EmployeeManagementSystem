using EMS.Application.Services.Employees;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;

namespace EMS.Application.Services.Compliance.Checks;

/// <summary>
/// B20 §5.7: current employees with an identity key whose login is disabled, or cannot be found (the key is not a
/// number, or no user has that id; N9). A temporary sign-in lockout (B13) is not "disabled". One EMS query, then one
/// batched User Management call (none when there is no numeric id). If User Management is unavailable the call throws
/// and the page shows this check as "could not run".
/// </summary>
public sealed class EmployeesLoginDisabledCheck : IComplianceCheck
{
    private readonly IBaseRepository<Employee> _employees;
    private readonly IEmployeeUserManagementGateway _gateway;

    public EmployeesLoginDisabledCheck(IBaseRepository<Employee> employees, IEmployeeUserManagementGateway gateway)
    {
        _employees = employees;
        _gateway = gateway;
    }

    public string Key => "employees-login-disabled";

    public int SortOrder => 55;

    public ComplianceSeverity Severity => ComplianceSeverity.Warning;

    public string Area => "Logins";

    public ComplianceCheckText Describe(ComplianceCheckContext context) => new(
        "Employees whose login is disabled or missing",
        "A current employee who cannot sign in may be locked out by mistake, or may have left without being offboarded.",
        "/employees?login=disabled&scope=current",
        "Open the employee list");

    public async Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
    {
        var organizationId = context.OrganizationId;
        var keys = await _employees.GetQueryable()
            .AsNoTracking()
            .Where(e => e.OrganizationId == organizationId
                        && !e.IsArchived
                        && (e.EmploymentStatus == EmploymentStatus.Active || e.EmploymentStatus == EmploymentStatus.Preboarding)
                        && !string.IsNullOrWhiteSpace(e.ExternalIdentityKey))
            .Select(e => e.ExternalIdentityKey)
            .ToListAsync(cancellationToken);

        var userIds = keys.Select(ComplianceRules.ParseUserId).ToList();
        var numericIds = userIds.Where(x => x.HasValue).Select(x => x!.Value).Distinct().OrderBy(x => x).ToList();
        IReadOnlyDictionary<int, EmployeeLinkedUserSnapshot> users = numericIds.Count == 0
            ? new Dictionary<int, EmployeeLinkedUserSnapshot>()
            : await _gateway.GetUsersByIdsAsync(numericIds, cancellationToken);

        var count = userIds.Count(id => id is null || !users.TryGetValue(id.Value, out var user) || !user.IsActive);
        return new ComplianceCheckOutcome(count, ComplianceText.Count(count, "employee", "employees"), Describe(context));
    }
}
