using System.Globalization;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Authorization;
using EMS.Application.Services.EmployeePortal;
using EMS.Domain.Database.Configurations;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using Pukar.Shared;

namespace EMS.Application.Services.Leave;

/// <summary>
/// B19 (requirements §6): voiding a wrong accrual run or year reset. Every ledger entry of the run gets one reversal
/// (the exact negative, dated like it), the balances move back, and the run is marked voided, all in one save. A voided
/// run is ignored by every run query, so its period or leave year can be run again. Full admins only until B33.
/// </summary>
public sealed class LeaveRunVoidService : ILeaveRunVoidService
{
    /// <summary>At most this many runs are listed (newest first).</summary>
    public const int MaxRuns = 100;

    /// <summary>At most this many balances going below zero are named in a preview.</summary>
    public const int MaxNegativeExamples = 20;

    public const string StatusLive = "Live";
    public const string StatusVoided = "Voided";
    public const string StatusBeforeLedger = "BeforeLedger";

    private readonly ILeaveAdminAccessService _leaveAdminAccess;
    private readonly ILinkedEmployeeService _linkedEmployeeService;
    private readonly IBaseRepository<LeaveAccrualRun> _runRepository;
    private readonly ILeaveBalanceRepository _balanceRepository;
    private readonly ILeaveLedgerRepository _ledgerRepository;
    private readonly IBaseRepository<Employee> _employeeRepository;
    private readonly ILeaveTypeRepository _leaveTypeRepository;
    private readonly IIdentityContext _identityContext;
    private readonly TimeProvider _timeProvider;

    public LeaveRunVoidService(
        ILeaveAdminAccessService leaveAdminAccess,
        ILinkedEmployeeService linkedEmployeeService,
        IBaseRepository<LeaveAccrualRun> runRepository,
        ILeaveBalanceRepository balanceRepository,
        ILeaveLedgerRepository ledgerRepository,
        IBaseRepository<Employee> employeeRepository,
        ILeaveTypeRepository leaveTypeRepository,
        IIdentityContext identityContext,
        TimeProvider timeProvider)
    {
        _leaveAdminAccess = leaveAdminAccess;
        _linkedEmployeeService = linkedEmployeeService;
        _runRepository = runRepository;
        _balanceRepository = balanceRepository;
        _ledgerRepository = ledgerRepository;
        _employeeRepository = employeeRepository;
        _leaveTypeRepository = leaveTypeRepository;
        _identityContext = identityContext;
        _timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<LeaveRunListItemResponseModel>> ListRunsAsync(
        int organizationId,
        bool includeVoided,
        CancellationToken cancellationToken = default)
    {
        await EnsureAdminAsync(cancellationToken);

        var all = await OrganizationRunsAsync(organizationId, cancellationToken);
        var shown = all
            .Where(x => includeVoided || x.VoidedAtUtc is null)
            .OrderByDescending(x => x.CompletedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(MaxRuns)
            .ToList();
        if (shown.Count == 0)
            return [];

        // One row per run and balance, so the counts need no DISTINCT inside a GROUP BY.
        var runIds = shown.Select(x => x.Id).ToList();
        var perBalance = await _ledgerRepository.GetQueryable()
            .AsNoTracking()
            .Where(x => x.LeaveAccrualRunId != null && runIds.Contains(x.LeaveAccrualRunId.Value))
            .GroupBy(x => new { RunId = x.LeaveAccrualRunId!.Value, x.LeaveBalanceId })
            .Select(g => new { g.Key.RunId, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var counts = perBalance
            .GroupBy(x => x.RunId)
            .ToDictionary(g => g.Key, g => (Entries: g.Sum(x => x.Count), Balances: g.Count()));

        var items = new List<LeaveRunListItemResponseModel>(shown.Count);
        foreach (var run in shown)
        {
            var blocked = await BlockedReasonAsync(run, all, cancellationToken);
            var count = counts.GetValueOrDefault(run.Id);
            items.Add(new LeaveRunListItemResponseModel
            {
                RunId = run.Id,
                Kind = run.RunKind == LeaveAccrualRunKind.YearReset ? "YearReset" : "Accrual",
                Title = Title(run),
                CompletedAtText = LeaveAmountText.Date(run.CompletedAtUtc.Date),
                EntriesCount = count.Entries,
                BalancesAffected = count.Balances,
                Status = run.VoidedAtUtc is not null
                    ? StatusVoided
                    : run.RecordsLedgerEntries ? StatusLive : StatusBeforeLedger,
                VoidedAtText = run.VoidedAtUtc is { } voidedAt ? LeaveAmountText.Date(voidedAt.Date) : null,
                VoidReason = run.VoidReason,
                CanVoid = blocked is null,
                CannotVoidReason = blocked,
            });
        }

        return items;
    }

    public async Task<LeaveRunVoidPreviewResponseModel> PreviewVoidAsync(int runId, CancellationToken cancellationToken = default)
    {
        await EnsureAdminAsync(cancellationToken);

        var run = await _runRepository.GetQueryable()
                      .AsNoTracking()
                      .Include(x => x.LeaveType)
                      .FirstOrDefaultAsync(x => x.Id == runId, cancellationToken)
                  ?? throw new BusinessRuleException(LeaveAdjustmentMessages.RunNotFound);

        var all = await OrganizationRunsAsync(run.OrganizationId, cancellationToken);
        var blocked = await BlockedReasonAsync(run, all, cancellationToken);
        var plan = await PlanAsync(run, tracked: false, cancellationToken);

        var negative = plan.Balances.Where(x => x.After < 0).ToList();
        var examples = await NegativeExamplesAsync(negative, cancellationToken);

        return new LeaveRunVoidPreviewResponseModel
        {
            Title = Title(run),
            CanVoid = blocked is null,
            BlockedReason = blocked,
            EntriesToReverse = plan.Entries.Count,
            BalancesAffected = plan.Balances.Count,
            EmployeesAffected = plan.Balances.Select(x => x.Balance.EmployeeId).Distinct().Count(),
            BalancesGoingNegative = negative.Count,
            NegativeExamples = examples,
            SummaryText = await SummaryAsync(run, plan, cancellationToken),
        };
    }

    public async Task<LeaveRunVoidResultResponseModel> VoidAsync(
        int runId,
        VoidLeaveRunRequestModel request,
        CancellationToken cancellationToken = default)
    {
        await EnsureAdminAsync(cancellationToken);

        // Tracked: the run's void fields are saved with the reversals ("... WHERE VoidedAtUtc IS NULL").
        var run = await _runRepository.GetQueryable()
                      .Include(x => x.LeaveType)
                      .FirstOrDefaultAsync(x => x.Id == runId, cancellationToken)
                  ?? throw new BusinessRuleException(LeaveAdjustmentMessages.RunNotFound);

        var reason = LeaveAdjustmentRules.NormaliseReason(request.Reason);

        var all = await OrganizationRunsAsync(run.OrganizationId, cancellationToken);
        var blocked = await BlockedReasonAsync(run, all, cancellationToken);
        if (blocked is not null)
            throw new BusinessRuleException(blocked);

        var plan = await PlanAsync(run, tracked: true, cancellationToken);
        var negative = plan.Balances.Count(x => x.After < 0);
        if (negative > 0 && !request.AllowNegativeBalance)
            throw new BusinessRuleException(LeaveAdjustmentMessages.VoidNegativeNotConfirmed(negative));

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var userId = _identityContext.GetCurrent()?.UserId;
        var linked = await _linkedEmployeeService.TryGetLinkedEmployeeAsync(cancellationToken);

        foreach (var item in plan.Balances)
        {
            var balance = item.Balance;
            var running = item.Before;
            foreach (var original in item.Entries)
            {
                var before = running;
                running -= original.Amount;
                await _ledgerRepository.AddAsync(
                    LeaveLedgerWriter.Reversal(
                        balance,
                        original,
                        LeaveLedgerSource.RunVoid,
                        reason,
                        linked?.Id,
                        run,
                        before,
                        running,
                        now,
                        userId),
                    cancellationToken);
                MoveBack(balance, original);
            }

            // A6: nothing reads it for amounts; it records that the balance is back at the end of the old year. An accrual
            // void leaves it at the voided period's as-of date (review C5, accepted): nothing reads it for amounts either,
            // and the re-run of the period sets it again.
            if (run.RunKind == LeaveAccrualRunKind.YearReset)
                balance.BalanceAsOfUtc = run.PeriodStartDate.Date.AddDays(-1);
            balance.UpdatedAtUtc = now;
            _balanceRepository.Update(balance);
        }

        // Review C1: rule 2 ("nothing has changed since the reset") is checked before the save, so a reset void marks
        // every other balance of the organisation updated too (values unchanged). Any approval, cancellation,
        // adjustment or run that changes one of them at the same moment then clashes on its row version (409).
        if (run.RunKind == LeaveAccrualRunKind.YearReset)
        {
            var planned = plan.Balances.Select(x => x.Balance.Id).ToList();
            var others = await _balanceRepository.GetQueryable()
                .Where(x => x.OrganizationId == run.OrganizationId && !planned.Contains(x.Id))
                .ToListAsync(cancellationToken);
            foreach (var other in others)
                _balanceRepository.Update(other);
        }

        // The run's own row version is checked by this save too: a catch-up written into the run, or an accrual or
        // adjustment relying on this reset, touches it, so it cannot slip past the void (review C1).
        run.VoidedAtUtc = now;
        run.VoidedByUserId = userId;
        run.VoidReason = reason;

        try
        {
            await _balanceRepository.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A balance's row version changed since it was read, or another void of this run saved first.
            throw new BusinessRuleException(LeaveAdjustmentMessages.VoidConflict);
        }
        catch (DbUpdateException ex) when (NamesIndex(ex, LeaveLedgerEntryConfiguration.ReversesIndexName))
        {
            throw new BusinessRuleException(LeaveAdjustmentMessages.VoidConflict);
        }

        var message = run.RunKind == LeaveAccrualRunKind.YearReset
            ? LeaveAdjustmentMessages.YearResetVoided(run.PeriodStartDate.Date)
            : LeaveAdjustmentMessages.AccrualVoided(Period(run).Describe());
        return new LeaveRunVoidResultResponseModel
        {
            Message = message,
            EntriesReversed = plan.Entries.Count,
            BalancesUpdated = plan.Balances.Count,
        };
    }

    /// <summary>
    /// Requirements §5.3 and §6.5: the field each reversed entry moved moves back. A reset void restores the available
    /// amount A (not the breakdown, which was never stored): the carry goes back to 0 and the close and forfeit go into
    /// the opening, so Opening = A.
    /// </summary>
    private static void MoveBack(LeaveBalance balance, LeaveLedgerEntry original)
    {
        switch (original.EntryType)
        {
            case LeaveLedgerEntryType.Accrual:
                balance.AccruedAmount -= original.Amount;
                break;
            case LeaveLedgerEntryType.CarryForward:
                balance.CarryForwardAmount -= original.Amount;
                break;
            case LeaveLedgerEntryType.YearEndClose:
            case LeaveLedgerEntryType.Forfeit:
                balance.OpeningBalance -= original.Amount;
                break;
            default:
                throw new InvalidOperationException($"A run entry of type {original.EntryType} cannot be voided.");
        }
    }

    /// <summary>Why the run cannot be voided (requirements §6.2 to §6.4), or null when it can.</summary>
    private async Task<string?> BlockedReasonAsync(
        LeaveAccrualRun run,
        IReadOnlyList<LeaveAccrualRun> organizationRuns,
        CancellationToken cancellationToken)
    {
        if (run.VoidedAtUtc is { } voidedAt)
            return LeaveAdjustmentMessages.RunAlreadyVoided(voidedAt);

        if (!run.RecordsLedgerEntries)
            return LeaveAdjustmentMessages.RunBeforeLedger;

        var live = organizationRuns.Where(x => x.VoidedAtUtc is null && x.Id != run.Id).ToList();
        if (run.RunKind == LeaveAccrualRunKind.Accrual)
        {
            // Undo the newest first: the accrual's leave year has been closed by a later reset.
            var laterReset = live
                .Where(x => x.RunKind == LeaveAccrualRunKind.YearReset && x.PeriodStartDate.Date > run.PeriodStartDate.Date)
                .OrderBy(x => x.PeriodStartDate)
                .FirstOrDefault();
            return laterReset is null ? null : LeaveAdjustmentMessages.AccrualClosedByReset(laterReset.PeriodStartDate.Date);
        }

        // Rule 1: any live run completed after the reset.
        var later = live
            .Where(x => x.CompletedAtUtc > run.CompletedAtUtc)
            .OrderBy(x => x.CompletedAtUtc)
            .ThenBy(x => x.Id)
            .ToList();
        if (later.Count > 0)
            return LeaveAdjustmentMessages.LaterRunsFirst(later.Select(Title));

        // Rule 2: any entry on the organisation's balances recorded after the reset (approved leave, refunds,
        // catch-ups, openings, adjustments, reversals). The reset's own entries share its completed time.
        var changedSince = await _ledgerRepository.GetQueryable()
            .AsNoTracking()
            .AnyAsync(x => x.OrganizationId == run.OrganizationId && x.RecordedAtUtc > run.CompletedAtUtc, cancellationToken);
        return changedSince ? LeaveAdjustmentMessages.LeaveChangedSinceReset : null;
    }

    /// <summary>The run's entries, grouped by balance, with each balance's available amount before and after the void.</summary>
    private async Task<VoidPlan> PlanAsync(LeaveAccrualRun run, bool tracked, CancellationToken cancellationToken)
    {
        var entries = await _ledgerRepository.GetQueryable()
            .AsNoTracking()
            .Where(x => x.LeaveAccrualRunId == run.Id)
            .OrderBy(x => x.LeaveBalanceId)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var balanceIds = entries.Select(x => x.LeaveBalanceId).Distinct().ToList();
        if (balanceIds.Count == 0)
            return new VoidPlan(entries, []);

        var query = _balanceRepository.GetQueryable();
        if (!tracked)
            query = query.AsNoTracking();
        var balances = await query
            .Where(x => balanceIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        var items = new List<VoidPlanBalance>(balanceIds.Count);
        foreach (var group in entries.GroupBy(x => x.LeaveBalanceId))
        {
            if (!balances.TryGetValue(group.Key, out var balance))
                throw new InvalidOperationException("A run entry's leave balance was not found.");

            var before = decimal.Round(LeaveBalanceMath.Available(balance), 2);
            var groupEntries = group.ToList();
            items.Add(new VoidPlanBalance(balance, groupEntries, before, before - groupEntries.Sum(x => x.Amount)));
        }

        return new VoidPlan(entries, items);
    }

    private async Task<List<LeaveRunVoidNegativeExampleResponseModel>> NegativeExamplesAsync(
        IReadOnlyList<VoidPlanBalance> negative,
        CancellationToken cancellationToken)
    {
        if (negative.Count == 0)
            return [];

        var listed = negative.Take(MaxNegativeExamples).ToList();
        var employeeIds = listed.Select(x => x.Balance.EmployeeId).Distinct().ToList();
        var leaveTypeIds = listed.Select(x => x.Balance.LeaveTypeId).Distinct().ToList();
        var employees = await _employeeRepository.GetQueryable()
            .AsNoTracking()
            .Where(x => employeeIds.Contains(x.Id))
            .Select(x => new { x.Id, x.FirstName, x.LastName, x.EmployeeNumber })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var leaveTypes = await _leaveTypeRepository.GetQueryable()
            .AsNoTracking()
            .Where(x => leaveTypeIds.Contains(x.Id))
            .Select(x => new { x.Id, x.Name, x.Unit })
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        return listed
            .Select(x =>
            {
                var employee = employees.GetValueOrDefault(x.Balance.EmployeeId);
                var leaveType = leaveTypes.GetValueOrDefault(x.Balance.LeaveTypeId);
                return new LeaveRunVoidNegativeExampleResponseModel
                {
                    EmployeeName = employee is null ? "Unknown" : $"{employee.FirstName} {employee.LastName}".Trim(),
                    EmployeeNumber = employee?.EmployeeNumber ?? string.Empty,
                    LeaveTypeName = leaveType?.Name ?? "Unknown",
                    BalanceAfterText = LeaveAmountText.Total(x.After, leaveType?.Unit ?? LeaveUnit.Days),
                };
            })
            .OrderBy(x => x.EmployeeName, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>"Takes back 87.60 hours of Annual leave from 3 employees." or the year-reset sentence.</summary>
    private async Task<string> SummaryAsync(LeaveAccrualRun run, VoidPlan plan, CancellationToken cancellationToken)
    {
        if (plan.Entries.Count == 0)
            return "This run has no entries to reverse.";

        var employees = plan.Balances.Select(x => x.Balance.EmployeeId).Distinct().Count();
        var employeesText = string.Create(CultureInfo.InvariantCulture, $"{employees} {(employees == 1 ? "employee" : "employees")}");
        if (run.RunKind == LeaveAccrualRunKind.YearReset)
        {
            var balances = plan.Balances.Count;
            var balancesText = string.Create(CultureInfo.InvariantCulture, $"{balances} {(balances == 1 ? "balance" : "balances")}");
            return $"Undoes the year reset for {balancesText} of {employeesText}: each goes back to its amount at the end of the leave year ending {LeaveAmountText.Date(run.PeriodStartDate.Date.AddDays(-1))}.";
        }

        var leaveTypeName = run.LeaveType?.Name;
        var unit = run.LeaveType?.Unit;
        if (leaveTypeName is null || unit is null)
        {
            var leaveType = await _leaveTypeRepository.GetQueryable()
                .AsNoTracking()
                .Where(x => x.Id == run.LeaveTypeId)
                .Select(x => new { x.Name, x.Unit })
                .FirstOrDefaultAsync(cancellationToken);
            leaveTypeName = leaveType?.Name ?? "leave";
            unit = leaveType?.Unit ?? LeaveUnit.Days;
        }

        var total = plan.Entries.Sum(x => x.Amount);
        return $"Takes back {LeaveAmountText.Size(total, unit.Value)} of {leaveTypeName} from {employeesText}.";
    }

    private async Task<List<LeaveAccrualRun>> OrganizationRunsAsync(int organizationId, CancellationToken cancellationToken)
        => await _runRepository.GetQueryable()
            .AsNoTracking()
            .Include(x => x.LeaveType)
            .Where(x => x.OrganizationId == organizationId)
            .ToListAsync(cancellationToken);

    private async Task EnsureAdminAsync(CancellationToken cancellationToken)
    {
        // Delivery manager decision (B19): full admins only until B33 scopes leave admins to an organisation.
        if (!await _leaveAdminAccess.IsAdminAsync(cancellationToken))
            throw new BusinessRuleException(LeaveAccessMessages.Denied);
    }

    private static LeaveAccrualPeriod Period(LeaveAccrualRun run) => new(run.PeriodStartDate.Date, run.PeriodEndDate.Date);

    private static string Title(LeaveAccrualRun run)
        => run.RunKind == LeaveAccrualRunKind.YearReset
            ? LeaveAdjustmentMessages.YearResetTitle(run.PeriodStartDate.Date)
            : LeaveAdjustmentMessages.AccrualTitle(run.LeaveType?.Name ?? "Leave", Period(run).Describe());

    private static bool NamesIndex(Exception exception, string indexName)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains(indexName, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private sealed record VoidPlan(IReadOnlyList<LeaveLedgerEntry> Entries, IReadOnlyList<VoidPlanBalance> Balances);

    private sealed record VoidPlanBalance(LeaveBalance Balance, IReadOnlyList<LeaveLedgerEntry> Entries, decimal Before, decimal After);
}
