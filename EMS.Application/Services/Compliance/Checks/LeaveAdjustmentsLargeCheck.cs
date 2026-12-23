using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;

namespace EMS.Application.Services.Compliance.Checks;

/// <summary>
/// B20 §5.11: people whose manual openings and adjustments in the last <c>LargeTotalWindowDays</c> add up, as sizes
/// (up and down both count), to at least <c>LargeTotalDays</c> for a days-based leave type or <c>LargeTotalHours</c> for
/// an hours-based one. Days and hours are never added together; reversals are left out (a correction). One grouped query.
/// </summary>
public sealed class LeaveAdjustmentsLargeCheck : IComplianceCheck
{
    private readonly ILeaveLedgerRepository _ledger;

    public LeaveAdjustmentsLargeCheck(ILeaveLedgerRepository ledger)
    {
        _ledger = ledger;
    }

    public string Key => "leave-adjustments-large";

    public int SortOrder => 80;

    public ComplianceSeverity Severity => ComplianceSeverity.Warning;

    public string Area => "Leave changes";

    public ComplianceCheckText Describe(ComplianceCheckContext context)
    {
        var days = ComplianceText.Number(context.Options.LargeTotalWindowDays);
        return new ComplianceCheckText(
            $"Large manual leave changes in a short time (last {days} days)",
            "Big manual changes in a few days can wipe out or inflate leave quickly, so it is worth checking they were meant.",
            $"/compliance/leave-changes?days={days}&kind=manual",
            "Review the changes");
    }

    public async Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
    {
        var organizationId = context.OrganizationId;
        var options = context.Options;
        var since = context.NowUtc.AddDays(-options.LargeTotalWindowDays);
        var totals = await _ledger.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId
                        && x.Source == LeaveLedgerSource.ManualAdjustment
                        && (x.EntryType == LeaveLedgerEntryType.ManualOpening || x.EntryType == LeaveLedgerEntryType.Adjustment)
                        && x.RecordedAtUtc >= since)
            .Select(x => new { x.RecordedByUserId, x.LeaveBalance.LeaveType.Unit, x.Amount })
            .GroupBy(x => new { x.RecordedByUserId, x.Unit })
            .Select(g => new { g.Key.RecordedByUserId, g.Key.Unit, Total = g.Sum(y => Math.Abs(y.Amount)) })
            .ToListAsync(cancellationToken);

        var count = totals
            .Where(x => x.Total >= (x.Unit == LeaveUnit.Hours ? options.LargeTotalHours : options.LargeTotalDays))
            .Select(x => x.RecordedByUserId)
            .Distinct()
            .Count();
        return new ComplianceCheckOutcome(count, ComplianceText.Count(count, "person", "people"), Describe(context));
    }
}
