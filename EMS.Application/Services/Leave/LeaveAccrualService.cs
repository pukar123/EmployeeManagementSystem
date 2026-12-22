using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Authorization;
using EMS.Domain.Database.Configurations;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using Pukar.Shared;

namespace EMS.Application.Services.Leave;

/// <summary>
/// Accrual runs and leave-year resets. Since B12 each run is recorded in <see cref="LeaveAccrualRun"/> (per
/// organisation, leave type and period for accrual; per organisation and leave-year start for a reset), so running the
/// same period again does not accrue it twice. The record is added in the same save as the balance changes, so either
/// both are saved or neither is. Balances carry a row version: a clash with any other balance change is a 409, never a
/// lost update.
/// <para>
/// Since B17 every balance change also writes leave ledger entries in that same save, and every accrual call also
/// catches up employees who started or returned after an earlier ledger-era period of the current leave year was
/// accrued (the ledger's accrual entry is the per-employee "already accrued" key).
/// </para>
/// </summary>
public sealed class LeaveAccrualService : ILeaveAccrualService
{
    private readonly ILeavePolicyRuleRepository _policyRepository;
    private readonly ILeaveBalanceRepository _balanceRepository;
    private readonly IBaseRepository<Employee> _employeeRepository;
    private readonly IBaseRepository<LeaveAccrualRun> _runRepository;
    private readonly ILeaveLedgerRepository _ledgerRepository;
    private readonly IBaseRepository<EmployeeEmploymentStatusHistory> _statusHistoryRepository;
    private readonly IIdentityContext _identityContext;
    private readonly TimeProvider _timeProvider;

    public LeaveAccrualService(
        ILeavePolicyRuleRepository policyRepository,
        ILeaveBalanceRepository balanceRepository,
        IBaseRepository<Employee> employeeRepository,
        IBaseRepository<LeaveAccrualRun> runRepository,
        ILeaveLedgerRepository ledgerRepository,
        IBaseRepository<EmployeeEmploymentStatusHistory> statusHistoryRepository,
        IIdentityContext identityContext,
        TimeProvider timeProvider)
    {
        _policyRepository = policyRepository;
        _balanceRepository = balanceRepository;
        _employeeRepository = employeeRepository;
        _runRepository = runRepository;
        _ledgerRepository = ledgerRepository;
        _statusHistoryRepository = statusHistoryRepository;
        _identityContext = identityContext;
        _timeProvider = timeProvider;
    }

    public async Task<LeaveAccrualRunResultResponseModel> RunAccrualAsync(
        RunLeaveAccrualRequestModel request,
        CancellationToken cancellationToken = default)
    {
        var organizationId = request.OrganizationId;
        var asOfDate = request.AsOfUtc.Date;
        var employees = await _employeeRepository.GetQueryable()
            .Where(x => x.OrganizationId == organizationId && !x.IsArchived && x.IsActive)
            .ToListAsync(cancellationToken);
        var policies = await _policyRepository.GetQueryable()
            .Include(x => x.LeaveType)
            .Where(x =>
                x.OrganizationId == organizationId &&
                x.IsActive &&
                x.EffectiveFromDateUtc <= asOfDate &&
                (!x.EffectiveToDateUtc.HasValue || x.EffectiveToDateUtc.Value >= asOfDate))
            .ToListAsync(cancellationToken);

        if (policies.Count == 0)
            throw new BusinessRuleException(LeaveAccrualMessages.NoActiveRules);

        // G2: never accrue into a leave year that has already been closed by a later reset. B19: voided runs are
        // treated as if they never happened, here and in every run query below.
        var latestReset = await _runRepository.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId && x.RunKind == LeaveAccrualRunKind.YearReset && x.VoidedAtUtc == null)
            .OrderByDescending(x => x.PeriodStartDate)
            .FirstOrDefaultAsync(cancellationToken);
        var latestResetStart = latestReset?.PeriodStartDate;
        if (latestResetStart.HasValue && asOfDate < latestResetStart.Value.Date)
        {
            throw new BusinessRuleException(
                LeaveAccrualMessages.AccrualBeforeLatestReset(asOfDate, latestResetStart.Value.Date));
        }

        // One rule per leave type: the latest effective-from date, then the highest id (D6).
        var targets = policies
            .GroupBy(x => x.LeaveTypeId)
            .Select(g => g.OrderByDescending(x => x.EffectiveFromDateUtc).ThenByDescending(x => x.Id).First())
            .OrderBy(x => x.LeaveTypeId)
            .Select(rule => new AccrualTarget(rule, LeaveAccrualPeriod.ForAccrual(rule.AccrualFrequency, asOfDate)))
            .ToList();

        // One query for every recorded accrual that could overlap any of the periods; exact overlap is checked per type.
        var leaveTypeIds = targets.Select(x => x.Rule.LeaveTypeId).ToList();
        var earliestStart = targets.Min(x => x.Period.Start);
        var latestEnd = targets.Max(x => x.Period.End);
        var recorded = await _runRepository.GetQueryable()
            .AsNoTracking()
            .Where(x =>
                x.OrganizationId == organizationId &&
                x.RunKind == LeaveAccrualRunKind.Accrual &&
                x.VoidedAtUtc == null &&
                x.LeaveTypeId.HasValue &&
                leaveTypeIds.Contains(x.LeaveTypeId.Value) &&
                x.PeriodStartDate <= latestEnd &&
                x.PeriodEndDate >= earliestStart)
            .ToListAsync(cancellationToken);

        foreach (var target in targets)
        {
            target.PreviousRun = recorded
                .Where(x => x.LeaveTypeId == target.Rule.LeaveTypeId && target.Period.Overlaps(x.PeriodStartDate, x.PeriodEndDate))
                .OrderByDescending(x => x.PeriodStartDate)
                .FirstOrDefault();
        }

        var toAccrue = targets.Where(x => x.PreviousRun is null).ToList();

        // B17 catch-up (requirements 5.4): ledger-era accrual runs of the current leave year for the targeted types.
        // Runs recorded before the ledger (RecordsLedgerEntries = 0) have no entries, so they are never candidates.
        var leaveYearFloor = latestResetStart?.Date ?? new DateTime(asOfDate.Year, 1, 1, 0, 0, 0, asOfDate.Kind);
        var recordedCandidates = await _runRepository.GetQueryable()
            .AsNoTracking()
            .Where(x =>
                x.OrganizationId == organizationId &&
                x.RunKind == LeaveAccrualRunKind.Accrual &&
                x.RecordsLedgerEntries &&
                x.VoidedAtUtc == null &&
                x.LeaveTypeId.HasValue &&
                leaveTypeIds.Contains(x.LeaveTypeId.Value) &&
                x.PeriodStartDate >= leaveYearFloor)
            .ToListAsync(cancellationToken);

        var skipped = targets.Where(x => x.PreviousRun is not null).ToList();
        var skippedPeriods = string.Join(
            ", ",
            skipped.Select(x => RecordedPeriod(x.PreviousRun!).Describe()).Distinct());

        if (toAccrue.Count == 0 && recordedCandidates.Count == 0)
            return BuildResult(organizationId, asOfDate, employees.Count, targets, toAccrue, skipped, skippedPeriods, catchUp: null);

        var context = await LoadWorkContextAsync(organizationId, leaveTypeIds, leaveYearFloor, employees, cancellationToken);

        foreach (var target in toAccrue)
            await AccrueCurrentPeriodAsync(organizationId, asOfDate, employees, target, context, cancellationToken);

        var catchUp = await CatchUpAsync(targets, recordedCandidates, employees, context, cancellationToken);

        if (toAccrue.Count > 0 || catchUp.Entries > 0)
        {
            // B19 review C1: this accrual relies on the latest reset (G2 and the leave-year floor), so it touches that
            // run's row version; a void of the reset saving at the same moment then makes one of the two a 409.
            if (latestReset is not null)
                _runRepository.Update(latestReset);

            await SaveRunAsync(
                LeaveAccrualRunConfiguration.AccrualPeriodIndexName,
                LeaveAccrualMessages.AccrualRunCollision,
                cancellationToken);
        }

        return BuildResult(organizationId, asOfDate, employees.Count, targets, toAccrue, skipped, skippedPeriods, catchUp);
    }

    public async Task<LeaveYearResetResultResponseModel> RunLeaveYearResetAsync(
        RunLeaveYearResetRequestModel request,
        CancellationToken cancellationToken = default)
    {
        var organizationId = request.OrganizationId;
        var startDate = request.LeaveYearStartDateUtc.Date;

        var resets = await _runRepository.GetQueryable()
            .AsNoTracking()
            .Where(x =>
                x.OrganizationId == organizationId &&
                x.RunKind == LeaveAccrualRunKind.YearReset &&
                x.VoidedAtUtc == null &&
                x.PeriodStartDate >= startDate)
            .ToListAsync(cancellationToken);

        // G1: never zero balances for an older year once a newer one has been reset.
        var later = resets
            .Where(x => x.PeriodStartDate.Date > startDate)
            .OrderByDescending(x => x.PeriodStartDate)
            .FirstOrDefault();
        if (later is not null)
            throw new BusinessRuleException(LeaveAccrualMessages.LaterYearAlreadyReset(later.PeriodStartDate.Date));

        var previous = resets.FirstOrDefault(x => x.PeriodStartDate.Date == startDate);
        if (previous is not null)
        {
            return new LeaveYearResetResultResponseModel
            {
                OrganizationId = organizationId,
                LeaveYearStartDateUtc = startDate,
                BalancesReset = 0,
                AlreadyReset = true,
                Message = LeaveAccrualMessages.AlreadyReset(startDate),
                PreviousRunCompletedAtUtc = previous.CompletedAtUtc,
            };
        }

        // Inactive rules are loaded too: the rule in effect on the last day of the closed year applies even if it was
        // deactivated since (review C5, the usual "deactivate the old rule, add a new one from 1 July" change).
        var policies = await _policyRepository.GetQueryable()
            .Where(x => x.OrganizationId == organizationId)
            .ToListAsync(cancellationToken);

        // B17 (D14, B12 review C10): the cap comes from the rule in effect on the last day of the year being closed.
        var yearEnd = startDate.AddDays(-1);
        var policyByLeaveType = policies
            .GroupBy(x => x.LeaveTypeId)
            .Select(g => (g.Key, Rule: ChooseCapRule(g, yearEnd)))
            .Where(x => x.Rule is not null)
            .ToDictionary(x => x.Key, x => x.Rule!);

        var balances = await _balanceRepository.GetQueryable()
            .Where(x => x.OrganizationId == organizationId)
            .ToListAsync(cancellationToken);

        // Review C6: a reset would turn a balance still doubled by the old reset bug into a real carry and erase the
        // fingerprint, so it waits until every such balance has been corrected or accepted by the ledger backfill.
        // B19 review C2: a balance with a manual opening or adjustment counts as reviewed too. B19 only writes those
        // on a balance that already agrees with its ledger, so its amount is explained by entries, not by the old bug;
        // otherwise an opening equal to the carry would block the reset with a flag the backfill could never clear.
        var looksDoubledIds = balances.Where(LeaveLedgerWriter.LooksDoubledFromOldReset).Select(x => x.Id).ToList();
        if (looksDoubledIds.Count > 0)
        {
            var withOpening = await _ledgerRepository.GetQueryable()
                .Where(x =>
                    (x.EntryType == LeaveLedgerEntryType.Opening ||
                     x.EntryType == LeaveLedgerEntryType.ManualOpening ||
                     x.EntryType == LeaveLedgerEntryType.Adjustment) &&
                    looksDoubledIds.Contains(x.LeaveBalanceId))
                .Select(x => x.LeaveBalanceId)
                .ToListAsync(cancellationToken);
            var unresolved = looksDoubledIds.Except(withOpening).OrderBy(x => x).ToList();
            if (unresolved.Count > 0)
                throw new BusinessRuleException(LeaveAccrualMessages.DoubledBalancesNotReviewed(unresolved));
        }

        var now = UtcNow();
        var userId = _identityContext.GetCurrent()?.UserId;
        var period = LeaveAccrualPeriod.ForYearReset(startDate);
        var resetRun = new LeaveAccrualRun
        {
            OrganizationId = organizationId,
            LeaveTypeId = null,
            RunKind = LeaveAccrualRunKind.YearReset,
            AccrualFrequency = null,
            LeavePolicyRuleId = null,
            PeriodStartDate = period.Start,
            PeriodEndDate = period.End,
            AsOfDate = startDate,
            EmployeesProcessed = balances.Select(x => x.EmployeeId).Distinct().Count(),
            BalancesCreated = 0,
            BalancesUpdated = balances.Count,
            CompletedAtUtc = now,
            CompletedByUserId = userId,
            RecordsLedgerEntries = true,
        };
        await _runRepository.AddAsync(resetRun, cancellationToken);

        foreach (var balance in balances)
        {
            var available = LeaveBalanceMath.Available(balance);

            var carryForward = available > 0 ? available : 0;
            decimal? cap = null;
            int? capRuleId = null;
            if (policyByLeaveType.TryGetValue(balance.LeaveTypeId, out var policy) &&
                policy.MaximumCarryForward.HasValue)
            {
                cap = Math.Max(0m, policy.MaximumCarryForward.Value); // a negative cap is refused on save (C1)
                capRuleId = policy.Id;
                carryForward = Math.Min(carryForward, cap.Value);
            }

            // Forfeit (cap excess or deficit written off), YearEndClose and CarryForward: their sum is the change below.
            foreach (var entry in LeaveLedgerWriter.YearReset(balance, available, carryForward, cap, capRuleId, resetRun, startDate, now, userId))
                await _ledgerRepository.AddAsync(entry, cancellationToken);

            // The carried amount lives only in CarryForwardAmount. The available-balance formula adds both
            // OpeningBalance and CarryForwardAmount, so writing the carry into both counted it twice (B11).
            balance.OpeningBalance = 0;
            balance.AccruedAmount = 0;
            balance.UsedAmount = 0;
            balance.AdjustedAmount = 0;
            balance.CarryForwardAmount = carryForward;
            balance.BalanceAsOfUtc = startDate;
            balance.UpdatedAtUtc = now;
            _balanceRepository.Update(balance);
        }

        await SaveRunAsync(
            LeaveAccrualRunConfiguration.YearResetPeriodIndexName,
            LeaveAccrualMessages.YearResetRunCollision,
            cancellationToken);

        return new LeaveYearResetResultResponseModel
        {
            OrganizationId = organizationId,
            LeaveYearStartDateUtc = startDate,
            BalancesReset = balances.Count,
            AlreadyReset = false,
            Message = LeaveAccrualMessages.YearResetCompleted(startDate),
        };
    }

    /// <summary>
    /// The rule whose cap applies at a reset: among all rules of one leave type, active or not, those in effect on the
    /// last day of the year being closed, latest effective-from then highest id (review C5: a rule deactivated since
    /// still decides the year it covered). When none is in effect that day, the latest active rule (the B12 choice), so
    /// existing data keeps working; null (no cap) when the leave type has no active rule either.
    /// </summary>
    private static LeavePolicyRule? ChooseCapRule(IEnumerable<LeavePolicyRule> rules, DateTime yearEnd)
    {
        var ordered = rules
            .OrderByDescending(x => x.EffectiveFromDateUtc)
            .ThenByDescending(x => x.Id)
            .ToList();

        return ordered.FirstOrDefault(x =>
                   x.EffectiveFromDateUtc.Date <= yearEnd &&
                   (!x.EffectiveToDateUtc.HasValue || x.EffectiveToDateUtc.Value.Date >= yearEnd))
               ?? ordered.FirstOrDefault(x => x.IsActive);
    }

    /// <summary>
    /// Loads, once per call, what both the current-period accrual and the catch-up need: the balances of the targeted
    /// leave types (one query, keyed like the unique index), the accrual periods each employee already has in the
    /// ledger for this leave year, and each employee's latest return date.
    /// </summary>
    private async Task<WorkContext> LoadWorkContextAsync(
        int organizationId,
        IReadOnlyList<int> leaveTypeIds,
        DateTime leaveYearFloor,
        IReadOnlyList<Employee> employees,
        CancellationToken cancellationToken)
    {
        // Leave types belong to one organisation, so the leave type filter keeps this to the organisation's balances.
        var balances = await _balanceRepository.GetQueryable()
            .Where(x => leaveTypeIds.Contains(x.LeaveTypeId))
            .ToListAsync(cancellationToken);
        var context = new WorkContext(organizationId, UtcNow(), _identityContext.GetCurrent()?.UserId);
        foreach (var balance in balances)
            context.Balances.TryAdd((balance.EmployeeId, balance.LeaveTypeId), balance);

        // B19: an accrual whose run was voided has been reversed, so it no longer counts as "already has this period"
        // (otherwise a re-run after a void would skip every employee).
        var voidedRunIds = await _runRepository.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId && x.VoidedAtUtc != null)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        var accrued = await _ledgerRepository.GetQueryable()
            .AsNoTracking()
            .Where(x =>
                x.EntryType == LeaveLedgerEntryType.Accrual &&
                leaveTypeIds.Contains(x.LeaveTypeId) &&
                x.PeriodEndDate >= leaveYearFloor &&
                (x.LeaveAccrualRunId == null || !voidedRunIds.Contains(x.LeaveAccrualRunId.Value)))
            .Select(x => new { x.EmployeeId, x.LeaveTypeId, x.PeriodStartDate, x.PeriodEndDate })
            .ToListAsync(cancellationToken);
        foreach (var entry in accrued.Where(x => x.PeriodStartDate.HasValue && x.PeriodEndDate.HasValue))
            context.AddAccruedPeriod(entry.EmployeeId, entry.LeaveTypeId, new LeaveAccrualPeriod(entry.PeriodStartDate!.Value.Date, entry.PeriodEndDate!.Value.Date));

        // The return date is the latest Inactive -> Active change (A5). Restores from archive record no date (§13 item 4).
        var employeeIds = employees.Select(x => x.Id).ToList();
        var returns = await _statusHistoryRepository.GetQueryable()
            .AsNoTracking()
            .Where(x =>
                employeeIds.Contains(x.EmployeeId) &&
                x.PreviousStatus == EmploymentStatus.Inactive &&
                x.NewStatus == EmploymentStatus.Active)
            .Select(x => new { x.EmployeeId, x.EffectiveDateUtc })
            .ToListAsync(cancellationToken);
        foreach (var group in returns.GroupBy(x => x.EmployeeId))
            context.ReturnedOn[group.Key] = group.Max(x => x.EffectiveDateUtc).Date;

        return context;
    }

    /// <summary>The current period for one leave type (requirements 5.3): amounts exactly as B12, plus an entry each.</summary>
    private async Task AccrueCurrentPeriodAsync(
        int organizationId,
        DateTime asOfDate,
        IReadOnlyList<Employee> employees,
        AccrualTarget target,
        WorkContext context,
        CancellationToken cancellationToken)
    {
        var policy = target.Rule;

        // The run record is created first so each entry can point at it; both are saved by the one save below.
        var run = new LeaveAccrualRun
        {
            OrganizationId = organizationId,
            LeaveTypeId = policy.LeaveTypeId,
            RunKind = LeaveAccrualRunKind.Accrual,
            AccrualFrequency = policy.AccrualFrequency,
            LeavePolicyRuleId = policy.Id,
            PeriodStartDate = target.Period.Start,
            PeriodEndDate = target.Period.End,
            AsOfDate = asOfDate,
            EmployeesProcessed = employees.Count,
            CompletedAtUtc = context.Now,
            CompletedByUserId = context.UserId,
            RecordsLedgerEntries = true,
        };
        target.NewRun = run;
        await _runRepository.AddAsync(run, cancellationToken);

        foreach (var employee in employees)
        {
            var existed = context.Balances.ContainsKey((employee.Id, policy.LeaveTypeId));
            var balance = await GetOrCreateBalanceAsync(employee.Id, policy.LeaveTypeId, asOfDate, context, cancellationToken);
            if (!existed)
                target.BalancesCreated++;

            // Same amount and proration as before B12 (D7) and B17 (D9).
            var amount = LeaveAccrualAmount.B12(policy, employee.DateJoined, asOfDate);

            balance.BalanceAsOfUtc = asOfDate;
            balance.UpdatedAtUtc = context.Now;
            target.BalancesUpdated++;

            // D6: no entry for a zero accrual, so a later catch-up can still accrue the period for this person.
            // Review C1: the amount is added only together with its entry, so the balance can never change without
            // one (a negative rate is refused when the rule is saved; an older rule with one accrues nothing here).
            if (amount.Amount > 0)
            {
                balance.AccruedAmount += amount.Amount;
                await _ledgerRepository.AddAsync(
                    LeaveLedgerWriter.Accrual(
                        balance,
                        policy,
                        target.Period,
                        amount,
                        asOfDate,
                        employee.DateJoined,
                        context.ReturnedOn.TryGetValue(employee.Id, out var returnedOn) ? returnedOn : null,
                        run,
                        recordedRunId: null,
                        LeaveLedgerSource.AccrualRun,
                        context.Now,
                        context.UserId),
                    cancellationToken);
                context.AddAccruedPeriod(employee.Id, policy.LeaveTypeId, target.Period);
            }
        }

        run.BalancesCreated = target.BalancesCreated;
        run.BalancesUpdated = target.BalancesUpdated;
    }

    /// <summary>
    /// Requirements 5.4: for each ledger-era period of this leave year (recorded before, or accrued by this call), accrue
    /// it to each eligible employee who has no accrual entry overlapping it. The amount is today's B12 formula as of the
    /// period end (or today, if the period has not ended), never earlier than the run's own as-of date.
    /// </summary>
    private async Task<CatchUpResult> CatchUpAsync(
        IReadOnlyList<AccrualTarget> targets,
        IReadOnlyList<LeaveAccrualRun> recordedCandidates,
        IReadOnlyList<Employee> employees,
        WorkContext context,
        CancellationToken cancellationToken)
    {
        var result = new CatchUpResult();
        var candidates = recordedCandidates
            .Select(run => new CatchUpCandidate(run, IsNew: false))
            .Concat(targets.Where(x => x.NewRun is not null).Select(x => new CatchUpCandidate(x.NewRun!, IsNew: true)))
            .OrderBy(x => x.Run.LeaveTypeId)
            .ThenBy(x => x.Run.PeriodStartDate)
            .ToList();
        if (candidates.Count == 0)
            return result;

        // A catch-up uses the period's own rule by id, even if it is no longer active (A6); a deleted rule skips the period.
        var ruleIds = candidates
            .Where(x => !x.IsNew && x.Run.LeavePolicyRuleId.HasValue)
            .Select(x => x.Run.LeavePolicyRuleId!.Value)
            .Distinct()
            .ToList();
        var rules = ruleIds.Count == 0
            ? new Dictionary<int, LeavePolicyRule>()
            : await _policyRepository.GetQueryable()
                .AsNoTracking()
                .Where(x => ruleIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, cancellationToken);

        var today = context.Now.Date;
        var touchedRuns = new HashSet<int>();
        foreach (var candidate in candidates)
        {
            var run = candidate.Run;
            var leaveTypeId = run.LeaveTypeId!.Value;
            var target = targets.First(x => x.Rule.LeaveTypeId == leaveTypeId);
            var period = RecordedPeriod(run);

            var missing = employees
                .Where(employee =>
                    employee.DateJoined.Date <= period.End &&
                    (!context.ReturnedOn.TryGetValue(employee.Id, out var returned) || returned <= period.End) &&
                    !context.HasAccruedPeriod(employee.Id, leaveTypeId, period))
                .ToList();
            if (missing.Count == 0)
                continue;

            var rule = candidate.IsNew
                ? target.Rule
                : run.LeavePolicyRuleId.HasValue ? rules.GetValueOrDefault(run.LeavePolicyRuleId.Value) : null;
            if (rule is null)
            {
                target.CatchUpSkippedPeriods.Add(period.Describe());
                continue;
            }

            var catchUpAsOf = Max(run.AsOfDate.Date, Min(period.End, today));
            foreach (var employee in missing)
            {
                var amount = LeaveAccrualAmount.B12(rule, employee.DateJoined, catchUpAsOf);
                if (amount.Amount <= 0)
                    continue; // Not started by then; a later run can still catch them up.

                var balance = await GetOrCreateBalanceAsync(employee.Id, leaveTypeId, catchUpAsOf, context, cancellationToken);
                balance.AccruedAmount += amount.Amount;
                if (balance.BalanceAsOfUtc < catchUpAsOf)
                    balance.BalanceAsOfUtc = catchUpAsOf;
                balance.UpdatedAtUtc = context.Now;

                await _ledgerRepository.AddAsync(
                    LeaveLedgerWriter.Accrual(
                        balance,
                        rule,
                        period,
                        amount,
                        catchUpAsOf,
                        employee.DateJoined,
                        context.ReturnedOn.TryGetValue(employee.Id, out var returnedOn) ? returnedOn : null,
                        candidate.IsNew ? run : null,
                        candidate.IsNew ? null : run.Id,
                        LeaveLedgerSource.AccrualCatchUp,
                        context.Now,
                        context.UserId),
                    cancellationToken);
                context.AddAccruedPeriod(employee.Id, leaveTypeId, period);

                // B19 review C1: a catch-up written into a recorded run touches that run's row version, so a void of the
                // run saving at the same moment cannot miss this entry (one of the two is a 409).
                if (!candidate.IsNew && touchedRuns.Add(run.Id))
                    _runRepository.Update(run);

                target.CatchUpEntries++;
                result.Entries++;
                result.EmployeeIds.Add(employee.Id);
                result.Periods.Add(period);
            }
        }

        return result;
    }

    /// <summary>
    /// The employee's balance for the leave type, created (as an insert) when missing. An existing balance is marked for
    /// update once, so its row version is checked by the save (D5).
    /// </summary>
    private async Task<LeaveBalance> GetOrCreateBalanceAsync(
        int employeeId,
        int leaveTypeId,
        DateTime asOfDate,
        WorkContext context,
        CancellationToken cancellationToken)
    {
        if (context.Balances.TryGetValue((employeeId, leaveTypeId), out var balance))
        {
            // Only existing rows are marked for update; a new row stays an insert.
            if (!context.CreatedThisCall.Contains(balance) && context.MarkedForUpdate.Add(balance))
                _balanceRepository.Update(balance);
            return balance;
        }

        balance = new LeaveBalance
        {
            OrganizationId = context.OrganizationId,
            EmployeeId = employeeId,
            LeaveTypeId = leaveTypeId,
            OpeningBalance = 0,
            AccruedAmount = 0,
            UsedAmount = 0,
            AdjustedAmount = 0,
            CarryForwardAmount = 0,
            BalanceAsOfUtc = asOfDate,
            CreatedAtUtc = context.Now,
            UpdatedAtUtc = context.Now,
        };
        await _balanceRepository.AddAsync(balance, cancellationToken);
        context.Balances[(employeeId, leaveTypeId)] = balance;
        context.CreatedThisCall.Add(balance);
        return balance;
    }

    /// <summary>
    /// Saves the balance changes, the run record and the ledger entries together. Every repository shares the request's
    /// DbContext, so this one save is one transaction: on any failure nothing is saved and the run can simply be run again.
    /// </summary>
    private async Task SaveRunAsync(string collisionIndexName, string collisionMessage, CancellationToken cancellationToken)
    {
        try
        {
            await _balanceRepository.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A balance's RowVersion changed since it was read (an approval, cancellation or another run).
            throw new BusinessRuleException(LeaveAccrualMessages.BalanceConflict);
        }
        catch (DbUpdateException ex) when (NamesIndex(ex, collisionIndexName))
        {
            // Another run for the same period saved its record first (the filtered unique index refused this one).
            throw new BusinessRuleException(collisionMessage);
        }
        catch (DbUpdateException ex) when (NamesIndex(ex, LeaveBalanceConfiguration.EmployeeLeaveTypeIndexName))
        {
            // Two runs created the same new balance at the same moment (unique employee + leave type index).
            throw new BusinessRuleException(LeaveAccrualMessages.BalanceConflict);
        }
        catch (DbUpdateException ex) when (NamesIndex(ex, LeaveLedgerEntryConfiguration.RunIndexName))
        {
            // B17: two catch-ups wrote the same entry (same balance, run and type) at the same moment.
            throw new BusinessRuleException(LeaveAccrualMessages.BalanceConflict);
        }

        // Any other DbUpdateException (foreign key, check constraint, trigger, truncation, overflow) is a real fault,
        // not a clash: it is not turned into a "run it again" 409 and reaches the API as a 500, where it is logged.
    }

    private static bool NamesIndex(Exception exception, string indexName)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current.Message.Contains(indexName, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;

    private static DateTime Max(DateTime a, DateTime b) => a >= b ? a : b;

    private static DateTime Min(DateTime a, DateTime b) => a <= b ? a : b;

    private static LeaveAccrualPeriod RecordedPeriod(LeaveAccrualRun run)
        => new(run.PeriodStartDate.Date, run.PeriodEndDate.Date);

    private static LeaveAccrualRunResultResponseModel BuildResult(
        int organizationId,
        DateTime asOfDate,
        int employeesProcessed,
        IReadOnlyList<AccrualTarget> targets,
        IReadOnlyList<AccrualTarget> toAccrue,
        IReadOnlyList<AccrualTarget> skipped,
        string skippedPeriods,
        CatchUpResult? catchUp)
    {
        var caughtUp = catchUp?.EmployeeIds.Count ?? 0;
        var catchUpPeriods = catchUp is null
            ? string.Empty
            : string.Join(", ", catchUp.Periods.OrderBy(x => x.Start).Select(x => x.Describe()).Distinct());

        string message;
        if (toAccrue.Count == 0)
        {
            message = caughtUp == 0
                ? LeaveAccrualMessages.AlreadyAccrued(skippedPeriods)
                : LeaveAccrualMessages.AlreadyAccruedWithCatchUp(skippedPeriods, caughtUp, catchUpPeriods);
        }
        else
        {
            message = skipped.Count == 0
                ? LeaveAccrualMessages.AccrualCompleted
                : LeaveAccrualMessages.PartlyAccrued(skippedPeriods);
            if (caughtUp > 0)
                message += LeaveAccrualMessages.CatchUpSentence(caughtUp, catchUpPeriods);
        }

        return new LeaveAccrualRunResultResponseModel
        {
            OrganizationId = organizationId,
            AsOfUtc = asOfDate,
            EmployeesProcessed = employeesProcessed,
            BalancesCreated = toAccrue.Sum(x => x.BalancesCreated),
            BalancesUpdated = toAccrue.Sum(x => x.BalancesUpdated),
            AlreadyAccrued = toAccrue.Count == 0,
            EmployeesCaughtUp = caughtUp,
            Message = message,
            LeaveTypes = targets.Select(ToResult).ToList(),
        };
    }

    private static LeaveAccrualLeaveTypeResultModel ToResult(AccrualTarget target)
    {
        var period = target.PreviousRun is null ? target.Period : RecordedPeriod(target.PreviousRun);
        return new LeaveAccrualLeaveTypeResultModel
        {
            LeaveTypeId = target.Rule.LeaveTypeId,
            LeaveTypeName = target.Rule.LeaveType?.Name ?? string.Empty,
            AccrualFrequency = target.Rule.AccrualFrequency,
            PeriodStartUtc = period.Start,
            PeriodEndUtc = period.End,
            AlreadyAccrued = target.PreviousRun is not null,
            PreviousRunCompletedAtUtc = target.PreviousRun?.CompletedAtUtc,
            BalancesCreated = target.BalancesCreated,
            BalancesUpdated = target.BalancesUpdated,
            CatchUpEntries = target.CatchUpEntries,
            CatchUpSkippedPeriods = string.Join(", ", target.CatchUpSkippedPeriods.Distinct()),
        };
    }

    /// <summary>The rule chosen for one leave type, its period, the overlapping recorded run (if any) and the counts.</summary>
    private sealed class AccrualTarget
    {
        public AccrualTarget(LeavePolicyRule rule, LeaveAccrualPeriod period)
        {
            Rule = rule;
            Period = period;
        }

        public LeavePolicyRule Rule { get; }
        public LeaveAccrualPeriod Period { get; }
        public LeaveAccrualRun? PreviousRun { get; set; }

        /// <summary>The run record this call creates for the current period (null when already accrued).</summary>
        public LeaveAccrualRun? NewRun { get; set; }

        public int BalancesCreated { get; set; }
        public int BalancesUpdated { get; set; }
        public int CatchUpEntries { get; set; }
        public List<string> CatchUpSkippedPeriods { get; } = [];
    }

    private sealed record CatchUpCandidate(LeaveAccrualRun Run, bool IsNew);

    private sealed class CatchUpResult
    {
        public int Entries { get; set; }
        public HashSet<int> EmployeeIds { get; } = [];
        public HashSet<LeaveAccrualPeriod> Periods { get; } = [];
    }

    /// <summary>What one accrual call has loaded and changed so far.</summary>
    private sealed class WorkContext
    {
        private readonly Dictionary<(int EmployeeId, int LeaveTypeId), List<LeaveAccrualPeriod>> _accrued = new();

        public WorkContext(int organizationId, DateTime now, int? userId)
        {
            OrganizationId = organizationId;
            Now = now;
            UserId = userId;
        }

        public int OrganizationId { get; }
        public DateTime Now { get; }
        public int? UserId { get; }
        public Dictionary<(int EmployeeId, int LeaveTypeId), LeaveBalance> Balances { get; } = new();
        public HashSet<LeaveBalance> CreatedThisCall { get; } = new(ReferenceEqualityComparer.Instance);
        public HashSet<LeaveBalance> MarkedForUpdate { get; } = new(ReferenceEqualityComparer.Instance);
        public Dictionary<int, DateTime> ReturnedOn { get; } = new();

        public void AddAccruedPeriod(int employeeId, int leaveTypeId, LeaveAccrualPeriod period)
        {
            if (!_accrued.TryGetValue((employeeId, leaveTypeId), out var periods))
            {
                periods = [];
                _accrued[(employeeId, leaveTypeId)] = periods;
            }

            periods.Add(period);
        }

        public bool HasAccruedPeriod(int employeeId, int leaveTypeId, LeaveAccrualPeriod period)
            => _accrued.TryGetValue((employeeId, leaveTypeId), out var periods)
               && periods.Any(x => period.Overlaps(x.Start, x.End));
    }
}
