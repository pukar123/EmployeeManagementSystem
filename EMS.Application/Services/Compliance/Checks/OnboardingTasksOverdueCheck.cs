using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;

namespace EMS.Application.Services.Compliance.Checks;

/// <summary>B20 §5.8: onboarding tasks of current employees that are not done and were due before now. Counted in tasks. One query.</summary>
public sealed class OnboardingTasksOverdueCheck : IComplianceCheck
{
    private readonly IBaseRepository<TaskItem> _tasks;

    public OnboardingTasksOverdueCheck(IBaseRepository<TaskItem> tasks)
    {
        _tasks = tasks;
    }

    public string Key => "onboarding-tasks-overdue";

    public int SortOrder => 60;

    public ComplianceSeverity Severity => ComplianceSeverity.Notice;

    public string Area => "Onboarding";

    public ComplianceCheckText Describe(ComplianceCheckContext context) => new(
        "Overdue onboarding tasks",
        "Unfinished onboarding steps, such as contracts, policies or training, can leave a new starter without what they need to work safely.",
        "/tasks?filter=overdue-onboarding",
        "Open tasks");

    public async Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
    {
        var count = await _tasks.GetQueryable()
            .AsNoTracking()
            .CountAsync(ComplianceRules.IsOverdueOnboardingTask(context.OrganizationId, context.NowUtc), cancellationToken);
        return new ComplianceCheckOutcome(count, ComplianceText.Count(count, "task", "tasks"), Describe(context));
    }
}
