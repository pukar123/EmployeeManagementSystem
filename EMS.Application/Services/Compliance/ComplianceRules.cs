using System.Globalization;
using System.Linq.Expressions;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;

namespace EMS.Application.Services.Compliance;

/// <summary>
/// B20 (requirements §5): the shared definitions. The checks and the Fix screens' named filters (employee directory,
/// documents list, tasks list) use the same predicates, so a count and the list it links to always agree.
/// <list type="bullet">
/// <item>A <b>current employee</b> is in the organisation, not archived, and Active or Preboarding.</item>
/// <item>A <b>manual change</b> is a ledger entry from <c>ManualAdjustment</c> (openings and adjustments) or
/// <c>ManualReversal</c>. Run-void reversals are not: a void is one action, recorded on the run.</item>
/// </list>
/// Every expression is written out in full (no composition), so EF Core translates it and the unit tests run it in memory.
/// </summary>
public static class ComplianceRules
{
    /// <summary>The current employees of the organisation.</summary>
    public static Expression<Func<Employee, bool>> IsCurrentEmployee(int organizationId)
        => e => e.OrganizationId == organizationId
                && !e.IsArchived
                && (e.EmploymentStatus == EmploymentStatus.Active || e.EmploymentStatus == EmploymentStatus.Preboarding);

    /// <summary>
    /// Current employees with no current manager (none, an archived, Inactive or Terminated one, or themselves), leaving
    /// out anyone at the top of a reporting line: someone with <b>no manager set at all</b> who is the manager of at least
    /// one other current employee (N3). A team lead whose own manager has left is still counted (review C1, round 2),
    /// because nobody can approve their leave.
    /// </summary>
    public static Expression<Func<Employee, bool>> HasNoCurrentManager(int organizationId)
        => e => e.OrganizationId == organizationId
                && !e.IsArchived
                && (e.EmploymentStatus == EmploymentStatus.Active || e.EmploymentStatus == EmploymentStatus.Preboarding)
                && (e.ManagerId == null
                    || e.ManagerId == e.Id
                    || e.Manager == null
                    || e.Manager.IsArchived
                    || e.Manager.EmploymentStatus == EmploymentStatus.Terminated
                    || e.Manager.EmploymentStatus == EmploymentStatus.Inactive)
                && !(e.ManagerId == null
                     && e.DirectReports.Any(r => r.Id != e.Id
                                                 && r.OrganizationId == organizationId
                                                 && !r.IsArchived
                                                 && (r.EmploymentStatus == EmploymentStatus.Active || r.EmploymentStatus == EmploymentStatus.Preboarding)));

    /// <summary>Current employees with no login: the identity key is null, empty or only spaces.</summary>
    public static Expression<Func<Employee, bool>> HasNoLogin(int organizationId)
        => e => e.OrganizationId == organizationId
                && !e.IsArchived
                && (e.EmploymentStatus == EmploymentStatus.Active || e.EmploymentStatus == EmploymentStatus.Preboarding)
                && string.IsNullOrWhiteSpace(e.ExternalIdentityKey);

    /// <summary>
    /// Documents held by a current employee of the organisation (an active, not deleted link) that expire between today
    /// and today + <paramref name="days"/>, both inclusive, by date. A document has no organisation of its own.
    /// </summary>
    public static Expression<Func<Document, bool>> IsExpiringSoon(int organizationId, DateTime todayUtc, int days)
    {
        var from = todayUtc.Date;
        var before = from.AddDays(days + 1);
        return d => d.ExpiryDate != null
                    && d.ExpiryDate >= from
                    && d.ExpiryDate < before
                    && d.EmployeeDocuments.Any(l => l.IsActive
                                                    && !l.IsDeleted
                                                    && l.Employee.OrganizationId == organizationId
                                                    && !l.Employee.IsArchived
                                                    && (l.Employee.EmploymentStatus == EmploymentStatus.Active || l.Employee.EmploymentStatus == EmploymentStatus.Preboarding));
    }

    /// <summary>Documents held by a current employee of the organisation whose expiry date is before today.</summary>
    public static Expression<Func<Document, bool>> IsExpired(int organizationId, DateTime todayUtc)
    {
        var today = todayUtc.Date;
        return d => d.ExpiryDate != null
                    && d.ExpiryDate < today
                    && d.EmployeeDocuments.Any(l => l.IsActive
                                                    && !l.IsDeleted
                                                    && l.Employee.OrganizationId == organizationId
                                                    && !l.Employee.IsArchived
                                                    && (l.Employee.EmploymentStatus == EmploymentStatus.Active || l.Employee.EmploymentStatus == EmploymentStatus.Preboarding));
    }

    /// <summary>
    /// Onboarding tasks (from a checklist) of current employees that are not completed and were due before
    /// <paramref name="nowUtc"/> (strict, as <c>GetProgressAsync</c> marks them overdue).
    /// </summary>
    public static Expression<Func<TaskItem, bool>> IsOverdueOnboardingTask(int organizationId, DateTime nowUtc)
        => t => t.EmployeeOnboardingChecklistId != null
                && t.Status != TaskWorkflowStatus.Completed
                && t.DueAtUtc != null
                && t.DueAtUtc < nowUtc
                && t.Employee.OrganizationId == organizationId
                && !t.Employee.IsArchived
                && (t.Employee.EmploymentStatus == EmploymentStatus.Active || t.Employee.EmploymentStatus == EmploymentStatus.Preboarding);

    /// <summary>
    /// The last accrual period that has fully ended before <paramref name="todayUtc"/>: the period before the one today
    /// is in. Monthly and PayCycle give the previous calendar month, Yearly the previous calendar year (as B12 runs).
    /// </summary>
    public static LeaveAccrualPeriod LastCompletedAccrualPeriod(AccrualFrequency frequency, DateTime todayUtc)
    {
        var current = LeaveAccrualPeriod.ForAccrual(frequency, todayUtc);
        return LeaveAccrualPeriod.ForAccrual(frequency, current.Start.AddDays(-1));
    }

    /// <summary>An identity key as a User Management user id (trimmed, invariant), or null when it is not a number.</summary>
    public static int? ParseUserId(string? externalIdentityKey)
    {
        if (string.IsNullOrWhiteSpace(externalIdentityKey))
            return null;

        return int.TryParse(externalIdentityKey.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;
    }
}
