using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;

namespace EMS.Application.Services.Compliance.Checks;

/// <summary>
/// B20 §5.5: pending (or modified, still pending) leave requests of current employees first submitted more than
/// <c>PendingLeaveDays</c> × 24 hours ago (strict; calendar time, no business days). One query.
/// </summary>
public sealed class LeaveRequestsWaitingCheck : IComplianceCheck
{
    private readonly ILeaveRequestRepository _requests;

    public LeaveRequestsWaitingCheck(ILeaveRequestRepository requests)
    {
        _requests = requests;
    }

    public string Key => "leave-requests-waiting";

    public int SortOrder => 40;

    public ComplianceSeverity Severity => ComplianceSeverity.Notice;

    public string Area => "Leave";

    public ComplianceCheckText Describe(ComplianceCheckContext context) => new(
        $"Leave requests waiting more than {ComplianceText.Number(context.Options.PendingLeaveDays)} days",
        "Long waits leave staff unable to plan and can mean leave is taken before anyone has approved it.",
        "/manager/team",
        "Open team approvals");

    public async Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
    {
        var organizationId = context.OrganizationId;
        var cutoff = context.NowUtc.AddDays(-context.Options.PendingLeaveDays);
        var count = await _requests.GetQueryable()
            .AsNoTracking()
            .CountAsync(
                r => r.OrganizationId == organizationId
                     && (r.Status == LeaveRequestStatus.Pending || r.Status == LeaveRequestStatus.ModifiedPending)
                     && r.SubmittedAtUtc < cutoff
                     && r.Employee.OrganizationId == organizationId
                     && !r.Employee.IsArchived
                     && (r.Employee.EmploymentStatus == EmploymentStatus.Active || r.Employee.EmploymentStatus == EmploymentStatus.Preboarding),
                cancellationToken);
        return new ComplianceCheckOutcome(count, ComplianceText.Count(count, "leave request", "leave requests"), Describe(context));
    }
}
