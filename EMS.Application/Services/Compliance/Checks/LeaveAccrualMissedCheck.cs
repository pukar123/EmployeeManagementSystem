using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;

namespace EMS.Application.Services.Compliance.Checks;

/// <summary>
/// B20 §5.4: active leave types whose rule (chosen as <c>RunAccrualAsync</c> chooses it: latest effective-from date,
/// then highest id) is in force on the last day of its last completed period, with no live accrual run overlapping
/// that period. A voided run does not count; a run from before the ledger does. Two queries: the rules, then the runs.
/// </summary>
public sealed class LeaveAccrualMissedCheck : IComplianceCheck
{
    private const string DefaultTitle = "Leave not accrued for the last completed period";

    private readonly ILeavePolicyRuleRepository _rules;
    private readonly IBaseRepository<LeaveAccrualRun> _runs;

    public LeaveAccrualMissedCheck(ILeavePolicyRuleRepository rules, IBaseRepository<LeaveAccrualRun> runs)
    {
        _rules = rules;
        _runs = runs;
    }

    public string Key => "leave-accrual-missed";

    public int SortOrder => 30;

    public ComplianceSeverity Severity => ComplianceSeverity.Warning;

    public string Area => "Leave";

    public ComplianceCheckText Describe(ComplianceCheckContext context) => new(
        DefaultTitle,
        "If accrual is not run, people's leave balances are too low and they may be told they cannot take leave they have earned.",
        "/leave/admin",
        "Open Leave Admin");

    public async Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
    {
        var organizationId = context.OrganizationId;
        var rules = await _rules.GetQueryable()
            .AsNoTracking()
            .Where(r => r.OrganizationId == organizationId && r.IsActive && r.LeaveType.IsActive)
            .Select(r => new { r.Id, r.LeaveTypeId, r.AccrualFrequency, r.EffectiveFromDateUtc, r.EffectiveToDateUtc })
            .ToListAsync(cancellationToken);

        // Each rule is judged on its own last completed period; of those in force then, the type uses the latest one.
        var targets = rules
            .Select(r => new { Rule = r, Period = ComplianceRules.LastCompletedAccrualPeriod(r.AccrualFrequency, context.TodayUtc) })
            .Where(x => x.Rule.EffectiveFromDateUtc.Date <= x.Period.End
                        && (x.Rule.EffectiveToDateUtc == null || x.Rule.EffectiveToDateUtc.Value.Date >= x.Period.End))
            .GroupBy(x => x.Rule.LeaveTypeId)
            .Select(g => g.OrderByDescending(x => x.Rule.EffectiveFromDateUtc).ThenByDescending(x => x.Rule.Id).First())
            .Select(x => (LeaveTypeId: x.Rule.LeaveTypeId, x.Period))
            .ToList();

        var text = Describe(context);
        if (targets.Count == 0)
            return new ComplianceCheckOutcome(0, ComplianceText.Count(0, "leave type", "leave types"), text);

        var leaveTypeIds = targets.Select(x => x.LeaveTypeId).ToList();
        var earliestStart = targets.Min(x => x.Period.Start);
        var latestEnd = targets.Max(x => x.Period.End);
        var runs = await _runs.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId
                        && x.RunKind == LeaveAccrualRunKind.Accrual
                        && x.VoidedAtUtc == null
                        && x.LeaveTypeId != null
                        && leaveTypeIds.Contains(x.LeaveTypeId.Value)
                        && x.PeriodStartDate <= latestEnd
                        && x.PeriodEndDate >= earliestStart)
            .Select(x => new { LeaveTypeId = x.LeaveTypeId!.Value, x.PeriodStartDate, x.PeriodEndDate })
            .ToListAsync(cancellationToken);

        var missing = targets
            .Where(t => !runs.Any(r => r.LeaveTypeId == t.LeaveTypeId && t.Period.Overlaps(r.PeriodStartDate, r.PeriodEndDate)))
            .ToList();

        var periods = missing.Select(x => x.Period).Distinct().ToList();
        if (periods.Count == 1)
            text = text with { Title = $"Leave not accrued for {periods[0].Describe()}" };

        return new ComplianceCheckOutcome(missing.Count, ComplianceText.Count(missing.Count, "leave type", "leave types"), text);
    }
}
