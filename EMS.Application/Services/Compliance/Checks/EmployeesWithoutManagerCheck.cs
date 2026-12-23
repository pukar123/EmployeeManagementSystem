using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;

namespace EMS.Application.Services.Compliance.Checks;

/// <summary>B20 §5.1: current employees with no current manager, leaving out the top of each reporting line. One query.</summary>
public sealed class EmployeesWithoutManagerCheck : IComplianceCheck
{
    private readonly IBaseRepository<Employee> _employees;

    public EmployeesWithoutManagerCheck(IBaseRepository<Employee> employees)
    {
        _employees = employees;
    }

    public string Key => "employees-without-manager";

    public int SortOrder => 10;

    public ComplianceSeverity Severity => ComplianceSeverity.Notice;

    public string Area => "People";

    public ComplianceCheckText Describe(ComplianceCheckContext context) => new(
        "Employees with no manager",
        "Without a manager nobody can approve their leave or follow up their onboarding.",
        "/employees?manager=none",
        "Open the employee list");

    public async Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
    {
        var count = await _employees.GetQueryable()
            .AsNoTracking()
            .CountAsync(ComplianceRules.HasNoCurrentManager(context.OrganizationId), cancellationToken);
        return new ComplianceCheckOutcome(count, ComplianceText.Count(count, "employee", "employees"), Describe(context));
    }
}
