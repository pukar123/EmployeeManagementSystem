using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;

namespace EMS.Application.Services.Compliance.Checks;

/// <summary>
/// B20 §5.9: pairs of people who each added leave (a manual opening or adjustment above 0) to the other's balance in
/// the last <c>AdjustmentWindowDays</c>. The receiver is the balance's employee, as a login (their identity key).
/// Changes later reversed still count (N11). One query; the pairs are worked out in memory.
/// </summary>
public sealed class LeaveAdjustmentsReciprocalCheck : IComplianceCheck
{
    private readonly ILeaveLedgerRepository _ledger;

    public LeaveAdjustmentsReciprocalCheck(ILeaveLedgerRepository ledger)
    {
        _ledger = ledger;
    }

    public string Key => "leave-adjustments-reciprocal";

    public int SortOrder => 70;

    public ComplianceSeverity Severity => ComplianceSeverity.Warning;

    public string Area => "Leave changes";

    public ComplianceCheckText Describe(ComplianceCheckContext context)
    {
        var days = ComplianceText.Number(context.Options.AdjustmentWindowDays);
        return new ComplianceCheckText(
            $"Leave admins who added leave to each other's balances (last {days} days)",
            "Two people raising each other's leave can be an honest coincidence, but it is also how leave fraud starts, so someone else should look.",
            $"/compliance/leave-changes?days={days}&kind=manual",
            "Review the changes");
    }

    public async Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
    {
        var organizationId = context.OrganizationId;
        var since = context.NowUtc.AddDays(-context.Options.AdjustmentWindowDays);
        var credits = await _ledger.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId
                        && x.Source == LeaveLedgerSource.ManualAdjustment
                        && (x.EntryType == LeaveLedgerEntryType.ManualOpening || x.EntryType == LeaveLedgerEntryType.Adjustment)
                        && x.Amount > 0
                        && x.RecordedAtUtc >= since
                        && x.RecordedByUserId != null)
            .Select(x => new { GiverId = x.RecordedByUserId!.Value, ReceiverKey = x.LeaveBalance.Employee.ExternalIdentityKey })
            .ToListAsync(cancellationToken);

        var edges = credits
            .Select(x => (Giver: x.GiverId, Receiver: ComplianceRules.ParseUserId(x.ReceiverKey)))
            .Where(x => x.Receiver.HasValue && x.Receiver.Value != x.Giver)
            .Select(x => (x.Giver, Receiver: x.Receiver!.Value))
            .ToHashSet();

        var count = edges.Count(e => e.Giver < e.Receiver && edges.Contains((e.Receiver, e.Giver)));
        return new ComplianceCheckOutcome(count, ComplianceText.Count(count, "pair", "pairs"), Describe(context));
    }
}
