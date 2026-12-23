using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;

namespace EMS.Application.Services.Compliance.Checks;

/// <summary>
/// B20 §5.10: people (by User Management user id; entries with no user are one "Unknown user") who recorded at least
/// <c>ManyAdjustmentsCount</c> manual changes (openings, adjustments and reversals; never run voids) in the last
/// <c>AdjustmentWindowDays</c>. One grouped query.
/// </summary>
public sealed class LeaveAdjustmentsManyCheck : IComplianceCheck
{
    private readonly ILeaveLedgerRepository _ledger;

    public LeaveAdjustmentsManyCheck(ILeaveLedgerRepository ledger)
    {
        _ledger = ledger;
    }

    public string Key => "leave-adjustments-many";

    public int SortOrder => 75;

    public ComplianceSeverity Severity => ComplianceSeverity.Notice;

    public string Area => "Leave changes";

    public ComplianceCheckText Describe(ComplianceCheckContext context)
    {
        var days = ComplianceText.Number(context.Options.AdjustmentWindowDays);
        return new ComplianceCheckText(
            $"People who made {ComplianceText.Number(context.Options.ManyAdjustmentsCount)} or more manual leave changes (last {days} days)",
            "A lot of manual changes by one person is unusual and worth a second look, even when each one has a reason.",
            $"/compliance/leave-changes?days={days}&kind=manual",
            "Review the changes");
    }

    public async Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
    {
        var organizationId = context.OrganizationId;
        var since = context.NowUtc.AddDays(-context.Options.AdjustmentWindowDays);
        var threshold = context.Options.ManyAdjustmentsCount;
        var count = await _ledger.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId
                        && (x.Source == LeaveLedgerSource.ManualAdjustment || x.Source == LeaveLedgerSource.ManualReversal)
                        && x.RecordedAtUtc >= since)
            .GroupBy(x => x.RecordedByUserId)
            .Where(g => g.Count() >= threshold)
            .CountAsync(cancellationToken);
        return new ComplianceCheckOutcome(count, ComplianceText.Count(count, "person", "people"), Describe(context));
    }
}
