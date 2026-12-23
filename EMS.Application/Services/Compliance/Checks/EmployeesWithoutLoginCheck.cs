using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;

namespace EMS.Application.Services.Compliance.Checks;

/// <summary>
/// B20 §5.6: current employees (Preboarding too) whose identity key is empty, so they have no login. One query, no
/// User Management call.
/// </summary>
public sealed class EmployeesWithoutLoginCheck : IComplianceCheck
{
    private readonly IBaseRepository<Employee> _employees;

    public EmployeesWithoutLoginCheck(IBaseRepository<Employee> employees)
    {
        _employees = employees;
    }

    public string Key => "employees-without-login";

    public int SortOrder => 50;

    public ComplianceSeverity Severity => ComplianceSeverity.Notice;

    public string Area => "Logins";

    public ComplianceCheckText Describe(ComplianceCheckContext context) => new(
        "Employees with no login",
        "Without a login they cannot see their leave or onboarding tasks or keep their details up to date.",
        "/employees?login=not_linked&scope=current",
        "Open the employee list");

    public async Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
    {
        var count = await _employees.GetQueryable()
            .AsNoTracking()
            .CountAsync(ComplianceRules.HasNoLogin(context.OrganizationId), cancellationToken);
        return new ComplianceCheckOutcome(count, ComplianceText.Count(count, "employee", "employees"), Describe(context));
    }
}
