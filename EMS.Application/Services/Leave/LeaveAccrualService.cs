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
/// same period again changes nothing. The record is added in the same save as the balance changes, so either both are
/// saved or neither is. Balances carry a row version: a clash with any other balance change is a 409, never a lost update.
/// </summary>
public sealed class LeaveAccrualService : ILeaveAccrualService
{
    private readonly ILeavePolicyRuleRepository _policyRepository;
    private readonly ILeaveBalanceRepository _balanceRepository;
    private readonly IBaseRepository<Employee> _employeeRepository;
    private readonly IBaseRepository<LeaveAccrualRun> _runRepository;
    private readonly IIdentityContext _identityContext;

    public LeaveAccrualService(
        ILeavePolicyRuleRepository policyRepository,
        ILeaveBalanceRepository balanceRepository,
        IBaseRepository<Employee> employeeRepository,
        IBaseRepository<LeaveAccrualRun> runRepository,
        IIdentityContext identityContext)
    {
        _policyRepository = policyRepository;
        _balanceRepository = balanceRepository;
        _employeeRepository = employeeRepository;
        _runRepository = runRepository;
        _identityContext = identityContext;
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

        // G2: never accrue into a leave year that has already been closed by a later reset.
        var latestResetStart = await _runRepository.GetQueryable()
            .Where(x => x.OrganizationId == organizationId && x.RunKind == LeaveAccrualRunKind.YearReset)
            .Select(x => (DateTime?)x.PeriodStartDate)
            .MaxAsync(cancellationToken);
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
        if (toAccrue.Count > 0)
        {
            await AccrueAsync(organizationId, asOfDate, employees, toAccrue, cancellationToken);
            await SaveRunAsync(
                LeaveAccrualRunConfiguration.AccrualPeriodIndexName,
                LeaveAccrualMessages.AccrualRunCollision,
                cancellationToken);
        }

        var skipped = targets.Where(x => x.PreviousRun is not null).ToList();
        var skippedPeriods = string.Join(
            ", ",
            skipped.Select(x => RecordedPeriod(x.PreviousRun!).Describe()).Distinct());

        return new LeaveAccrualRunResultResponseModel
        {
            OrganizationId = organizationId,
            AsOfUtc = asOfDate,
            EmployeesProcessed = employees.Count,
            BalancesCreated = toAccrue.Sum(x => x.BalancesCreated),
            BalancesUpdated = toAccrue.Sum(x => x.BalancesUpdated),
            AlreadyAccrued = toAccrue.Count == 0,
            Message = toAccrue.Count == 0
                ? LeaveAccrualMessages.AlreadyAccrued(skippedPeriods)
                : skipped.Count == 0
                    ? LeaveAccrualMessages.AccrualCompleted
                    : LeaveAccrualMessages.PartlyAccrued(skippedPeriods),
            LeaveTypes = targets.Select(ToResult).ToList(),
        };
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

        var policies = await _policyRepository.GetQueryable()
            .Where(x => x.OrganizationId == organizationId && x.IsActive)
            .ToListAsync(cancellationToken);

        var policyByLeaveType = policies
            .GroupBy(x => x.LeaveTypeId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.EffectiveFromDateUtc).ThenByDescending(x => x.Id).First());

        var balances = await _balanceRepository.GetQueryable()
            .Where(x => x.OrganizationId == organizationId)
            .ToListAsync(cancellationToken);

        var now = DateTime.UtcNow;
        foreach (var balance in balances)
        {
            var available = balance.OpeningBalance
                + balance.AccruedAmount
                + balance.AdjustedAmount
                + balance.CarryForwardAmount
                - balance.UsedAmount;

            var carryForward = available > 0 ? available : 0;
            if (policyByLeaveType.TryGetValue(balance.LeaveTypeId, out var policy) &&
                policy.MaximumCarryForward.HasValue)
            {
                carryForward = Math.Min(carryForward, policy.MaximumCarryForward.Value);
            }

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

        var period = LeaveAccrualPeriod.ForYearReset(startDate);
        await _runRepository.AddAsync(
            new LeaveAccrualRun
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
                CompletedByUserId = _identityContext.GetCurrent().UserId,
            },
            cancellationToken);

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

    private async Task AccrueAsync(
        int organizationId,
        DateTime asOfDate,
        IReadOnlyList<Employee> employees,
        IReadOnlyList<AccrualTarget> toAccrue,
        CancellationToken cancellationToken)
    {
        // One query for every balance of the leave types to accrue (leave types belong to one organisation), keyed by
        // the same (employee, leave type) pair as the unique index, so the lookup matches the old per-employee query.
        var leaveTypeIds = toAccrue.Select(x => x.Rule.LeaveTypeId).ToList();
        var balances = await _balanceRepository.GetQueryable()
            .Where(x => leaveTypeIds.Contains(x.LeaveTypeId))
            .ToListAsync(cancellationToken);
        var balanceByKey = new Dictionary<(int EmployeeId, int LeaveTypeId), LeaveBalance>();
        foreach (var balance in balances)
            balanceByKey.TryAdd((balance.EmployeeId, balance.LeaveTypeId), balance);

        var now = DateTime.UtcNow;
        var completedBy = _identityContext.GetCurrent().UserId;

        foreach (var target in toAccrue)
        {
            var policy = target.Rule;
            foreach (var employee in employees)
            {
                if (!balanceByKey.TryGetValue((employee.Id, policy.LeaveTypeId), out var balance))
                {
                    balance = new LeaveBalance
                    {
                        OrganizationId = organizationId,
                        EmployeeId = employee.Id,
                        LeaveTypeId = policy.LeaveTypeId,
                        OpeningBalance = 0,
                        AccruedAmount = 0,
                        UsedAmount = 0,
                        AdjustedAmount = 0,
                        CarryForwardAmount = 0,
                        BalanceAsOfUtc = asOfDate,
                        CreatedAtUtc = now,
                        UpdatedAtUtc = now,
                    };
                    await _balanceRepository.AddAsync(balance, cancellationToken);
                    balanceByKey[(employee.Id, policy.LeaveTypeId)] = balance;
                    target.BalancesCreated++;
                }
                else
                {
                    // Only existing rows are marked for update; a new row stays an insert.
                    _balanceRepository.Update(balance);
                }

                // Same amount and proration as before B12 (D7).
                var accrual = policy.AccrualRatePerPeriod;
                if (policy.EnableProration)
                {
                    var daysInMonth = DateTime.DaysInMonth(asOfDate.Year, asOfDate.Month);
                    var workedDays = Math.Clamp((asOfDate - employee.DateJoined.Date).Days + 1, 0, daysInMonth);
                    if (workedDays < daysInMonth)
                        accrual = decimal.Round(accrual * workedDays / daysInMonth, 2);
                }

                balance.AccruedAmount += accrual;
                balance.BalanceAsOfUtc = asOfDate;
                balance.UpdatedAtUtc = now;
                target.BalancesUpdated++;
            }

            await _runRepository.AddAsync(
                new LeaveAccrualRun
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
                    BalancesCreated = target.BalancesCreated,
                    BalancesUpdated = target.BalancesUpdated,
                    CompletedAtUtc = now,
                    CompletedByUserId = completedBy,
                },
                cancellationToken);
        }
    }

    /// <summary>
    /// Saves the balance changes and the run record together. Every repository shares the request's DbContext, so
    /// this one save is one transaction: on any failure nothing is saved and the run can simply be run again.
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

        // Any other DbUpdateException (foreign key, check constraint, truncation, overflow) is a real fault, not a
        // clash: it is not turned into a "run it again" 409 and reaches the API as a 500, where it is logged.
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

    private static LeaveAccrualPeriod RecordedPeriod(LeaveAccrualRun run)
        => new(run.PeriodStartDate.Date, run.PeriodEndDate.Date);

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
        public int BalancesCreated { get; set; }
        public int BalancesUpdated { get; set; }
    }
}
