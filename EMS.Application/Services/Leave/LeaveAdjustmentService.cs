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
/// B19: manual openings, adjustments and their reversals (requirements §4 and §5). The leave admin check runs before
/// any data is read, so a caller without access always gets 403. Each change is one append-only ledger entry (B17)
/// added in the same save as the balance change; the balance is tracked and marked updated, so its row version is
/// checked (B12) and a clash is a 409, never a lost update.
/// </summary>
public sealed class LeaveAdjustmentService : ILeaveAdjustmentService
{
    /// <summary>At most this many manual changes are listed (newest first).</summary>
    public const int MaxItems = 200;

    private readonly ILeaveAdminAccessService _leaveAdminAccess;
    private readonly ILinkedEmployeeService _linkedEmployeeService;
    private readonly IBaseRepository<Employee> _employeeRepository;
    private readonly ILeaveTypeRepository _leaveTypeRepository;
    private readonly ILeaveBalanceRepository _balanceRepository;
    private readonly ILeaveLedgerRepository _ledgerRepository;
    private readonly IBaseRepository<LeaveAccrualRun> _runRepository;
    private readonly IIdentityContext _identityContext;
    private readonly TimeProvider _timeProvider;

    public LeaveAdjustmentService(
        ILeaveAdminAccessService leaveAdminAccess,
        ILinkedEmployeeService linkedEmployeeService,
        IBaseRepository<Employee> employeeRepository,
        ILeaveTypeRepository leaveTypeRepository,
        ILeaveBalanceRepository balanceRepository,
        ILeaveLedgerRepository ledgerRepository,
        IBaseRepository<LeaveAccrualRun> runRepository,
        IIdentityContext identityContext,
        TimeProvider timeProvider)
    {
        _leaveAdminAccess = leaveAdminAccess;
        _linkedEmployeeService = linkedEmployeeService;
        _employeeRepository = employeeRepository;
        _leaveTypeRepository = leaveTypeRepository;
        _balanceRepository = balanceRepository;
        _ledgerRepository = ledgerRepository;
        _runRepository = runRepository;
        _identityContext = identityContext;
        _timeProvider = timeProvider;
    }

    public async Task<LeaveBalanceAdjustmentsResponseModel> GetAdjustmentsAsync(
        int employeeId,
        int leaveTypeId,
        CancellationToken cancellationToken = default)
    {
        await EnsureLeaveAdminAsync(cancellationToken);
        var linked = await _linkedEmployeeService.TryGetLinkedEmployeeAsync(cancellationToken);

        var employee = await LoadEmployeeAsync(employeeId, cancellationToken);
        var leaveType = await LoadLeaveTypeAsync(leaveTypeId, employee.OrganizationId, cancellationToken);
        var unit = leaveType.Unit;
        var today = Today();
        var leaveYear = await CurrentLeaveYearAsync(employee.OrganizationId, today, cancellationToken);

        var balance = await _balanceRepository.GetQueryable()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.EmployeeId == employeeId && x.LeaveTypeId == leaveTypeId, cancellationToken);

        var available = 0m;
        var agrees = true;
        DateTime? historyStart = null;
        var items = new List<LeaveLedgerEntry>();
        var reversedOn = new Dictionary<long, DateTime>();
        LeaveLedgerEntry? liveOpening = null;
        if (balance is not null)
        {
            available = decimal.Round(LeaveBalanceMath.Available(balance), 2);
            agrees = await LedgerAgreesAsync(balance, cancellationToken);
            historyStart = await HistoryStartAsync(balance.Id, cancellationToken);
            items = await EntriesOf(balance.Id)
                .Where(x =>
                    x.EntryType == LeaveLedgerEntryType.ManualOpening ||
                    x.EntryType == LeaveLedgerEntryType.Adjustment ||
                    x.EntryType == LeaveLedgerEntryType.Reversal)
                .OrderByDescending(x => x.RecordedAtUtc)
                .ThenByDescending(x => x.Id)
                .Take(MaxItems)
                .ToListAsync(cancellationToken);
            reversedOn = await ReversedOnAsync(balance.Id, cancellationToken);
            liveOpening = await LiveOpeningAsync(balance.Id, leaveYear.Start, cancellationToken);
        }

        string? cannotChange = null;
        if (employee.IsArchived)
            cannotChange = LeaveAdjustmentMessages.EmployeeArchived;
        else if (linked?.Id == employeeId)
            cannotChange = LeaveAdjustmentMessages.OwnBalance;
        else if (!agrees)
            cannotChange = LeaveAdjustmentMessages.HistoryNotComplete;
        else if (LeaveAdjustmentRules.ClosedByEarlyReset(leaveYear.Start, today))
            cannotChange = LeaveAdjustmentMessages.ClosedByEarlyReset(leaveYear.Start);

        var cannotAddOpening = cannotChange;
        if (cannotAddOpening is null && balance is null && !leaveType.IsActive)
            cannotAddOpening = LeaveAdjustmentMessages.LeaveTypeInactive;
        if (cannotAddOpening is null && liveOpening is not null)
            cannotAddOpening = LeaveAdjustmentMessages.OpeningExists(liveOpening.RecordedAtUtc);

        // An adjustment needs a balance; the opening can start one.
        if (cannotChange is null && balance is null)
            cannotChange = LeaveAdjustmentMessages.NoBalanceYet(leaveType.Name);

        var names = await NamesAsync(items, cancellationToken);
        var listed = items
            .Select(entry =>
            {
                var text = LeaveLedgerDescriber.Describe(entry, unit, id => names.GetValueOrDefault(id), viewerIsEmployee: false);
                var personId = LeaveLedgerDescriber.PersonEmployeeId(entry);
                var isReversed = reversedOn.TryGetValue(entry.Id, out var reversedAt);
                string? cannotReverse = null;
                if (entry.EntryType == LeaveLedgerEntryType.Reversal)
                    cannotReverse = LeaveAdjustmentMessages.CannotReverseReversal;
                else if (isReversed)
                    cannotReverse = LeaveAdjustmentMessages.AlreadyReversed(reversedAt);
                else if (entry.EffectiveDate.Date < leaveYear.Start)
                    cannotReverse = LeaveAdjustmentMessages.EntryInClosedYear;
                else if (cannotChange is not null)
                    cannotReverse = cannotChange;

                return new LeaveBalanceAdjustmentItemResponseModel
                {
                    EntryId = entry.Id,
                    Kind = entry.EntryType.ToString(),
                    Label = text.EntryLabel,
                    Date = DateOnly.FromDateTime(entry.EffectiveDate.Date),
                    DateText = LeaveAmountText.Date(entry.EffectiveDate.Date),
                    Amount = entry.Amount,
                    AmountText = LeaveAmountText.Signed(entry.Amount, unit),
                    Reason = entry.Reason,
                    RecordedByName = personId.HasValue ? names.GetValueOrDefault(personId.Value) : null,
                    RecordedAtText = LeaveAmountText.Date(entry.RecordedAtUtc.Date),
                    IsReversed = isReversed,
                    ReversedOnText = isReversed ? LeaveAmountText.Date(reversedAt.Date) : null,
                    CanReverse = cannotReverse is null,
                    CannotReverseReason = cannotReverse,
                };
            })
            .ToList();

        return new LeaveBalanceAdjustmentsResponseModel
        {
            EmployeeName = $"{employee.FirstName} {employee.LastName}".Trim(),
            LeaveTypeName = leaveType.Name,
            UnitLabel = LeaveAmountText.UnitWord(unit),
            HasBalance = balance is not null,
            CurrentBalance = available,
            CurrentBalanceText = LeaveAmountText.Total(available, unit),
            LeaveYearLabel = LeaveAmountText.YearRange(leaveYear.Start, leaveYear.End),
            EarliestDate = DateOnly.FromDateTime(LeaveAdjustmentRules.EarliestDate(leaveYear.Start, historyStart, employee.DateJoined)),
            LatestDate = DateOnly.FromDateTime(today),
            MaxAmount = LeaveAdjustmentMessages.MaxAmount(unit),
            CanAddOpening = cannotAddOpening is null,
            CannotAddOpeningReason = cannotAddOpening,
            CanChange = cannotChange is null,
            CannotChangeReason = cannotChange,
            Items = listed,
        };
    }

    public Task<LeaveBalanceChangeResultResponseModel> AddOpeningAsync(
        int employeeId,
        int leaveTypeId,
        CreateLeaveBalanceAdjustmentRequestModel request,
        CancellationToken cancellationToken = default)
        => AddManualAsync(LeaveLedgerEntryType.ManualOpening, employeeId, leaveTypeId, request, cancellationToken);

    public Task<LeaveBalanceChangeResultResponseModel> AddAdjustmentAsync(
        int employeeId,
        int leaveTypeId,
        CreateLeaveBalanceAdjustmentRequestModel request,
        CancellationToken cancellationToken = default)
        => AddManualAsync(LeaveLedgerEntryType.Adjustment, employeeId, leaveTypeId, request, cancellationToken);

    public async Task<LeaveBalanceChangeResultResponseModel> ReverseAsync(
        long entryId,
        ReverseLeaveLedgerEntryRequestModel request,
        CancellationToken cancellationToken = default)
    {
        await EnsureLeaveAdminAsync(cancellationToken);

        var original = await _ledgerRepository.GetQueryable()
                           .AsNoTracking()
                           .FirstOrDefaultAsync(x => x.Id == entryId, cancellationToken)
                       ?? throw new BusinessRuleException(LeaveAdjustmentMessages.EntryNotFound);

        var linked = await _linkedEmployeeService.TryGetLinkedEmployeeAsync(cancellationToken);
        if (linked?.Id == original.EmployeeId)
            throw new BusinessRuleException(LeaveAccessMessages.Denied);

        var reason = LeaveAdjustmentRules.NormaliseReason(request.Reason);

        // Requirements §5.1: only manual openings and adjustments are reversed here.
        var notReversible = original.EntryType switch
        {
            LeaveLedgerEntryType.ManualOpening or LeaveLedgerEntryType.Adjustment => null,
            LeaveLedgerEntryType.Reversal => LeaveAdjustmentMessages.CannotReverseReversal,
            LeaveLedgerEntryType.Opening => LeaveAdjustmentMessages.CannotReverseHistoryOpening,
            LeaveLedgerEntryType.Taken or LeaveLedgerEntryType.Refund => LeaveAdjustmentMessages.CannotReverseLeave,
            _ => LeaveAdjustmentMessages.CannotReverseRunEntry,
        };
        if (notReversible is not null)
            throw new BusinessRuleException(notReversible);

        var reversedAt = await _ledgerRepository.GetQueryable()
            .AsNoTracking()
            .Where(x => x.ReversesEntryId == original.Id)
            .Select(x => (DateTime?)x.RecordedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
        if (reversedAt.HasValue)
            throw new BusinessRuleException(LeaveAdjustmentMessages.AlreadyReversed(reversedAt.Value));

        var employee = await LoadEmployeeAsync(original.EmployeeId, cancellationToken);
        if (employee.IsArchived)
            throw new BusinessRuleException(LeaveAdjustmentMessages.EmployeeArchived);
        var leaveType = await LoadLeaveTypeAsync(original.LeaveTypeId, employee.OrganizationId, cancellationToken);
        var unit = leaveType.Unit;

        var (leaveYear, latestReset) = await LeaveYearContextAsync(employee.OrganizationId, Today(), cancellationToken);
        if (original.EffectiveDate.Date < leaveYear.Start)
            throw new BusinessRuleException(LeaveAdjustmentMessages.EntryInClosedYear);

        // Tracked: the balance row is part of the save, so its row version is checked.
        var balance = await _balanceRepository.GetQueryable()
                          .FirstOrDefaultAsync(x => x.Id == original.LeaveBalanceId, cancellationToken)
                      ?? throw new BusinessRuleException(LeaveAdjustmentMessages.EntryNotFound);
        if (!await LedgerAgreesAsync(balance, cancellationToken))
            throw new BusinessRuleException(LeaveAdjustmentMessages.HistoryNotComplete);

        var before = decimal.Round(LeaveBalanceMath.Available(balance), 2);
        var after = before - original.Amount;
        LeaveAdjustmentRules.EnsureNegativeConfirmed(after, request.AllowNegativeBalance, unit);

        var now = UtcNow();
        var entry = LeaveLedgerWriter.Reversal(
            balance,
            original,
            LeaveLedgerSource.ManualReversal,
            reason,
            linked?.Id,
            run: null,
            before,
            after,
            now,
            _identityContext.GetCurrent()?.UserId);

        // Requirements §5.3: the field the original moved moves back.
        if (original.EntryType == LeaveLedgerEntryType.ManualOpening)
            balance.OpeningBalance -= original.Amount;
        else
            balance.AdjustedAmount -= original.Amount;
        balance.UpdatedAtUtc = now;
        _balanceRepository.Update(balance);
        TouchLatestReset(latestReset);

        await _ledgerRepository.AddAsync(entry, cancellationToken);
        await SaveAsync(cancellationToken);

        return Result("Reversal", leaveType.Name, before, after, unit);
    }

    private async Task<LeaveBalanceChangeResultResponseModel> AddManualAsync(
        LeaveLedgerEntryType type,
        int employeeId,
        int leaveTypeId,
        CreateLeaveBalanceAdjustmentRequestModel request,
        CancellationToken cancellationToken)
    {
        await EnsureLeaveAdminAsync(cancellationToken);

        // Nobody changes their own leave (N4), admins included.
        var linked = await _linkedEmployeeService.TryGetLinkedEmployeeAsync(cancellationToken);
        if (linked?.Id == employeeId)
            throw new BusinessRuleException(LeaveAccessMessages.Denied);

        var employee = await LoadEmployeeAsync(employeeId, cancellationToken);
        if (employee.IsArchived)
            throw new BusinessRuleException(LeaveAdjustmentMessages.EmployeeArchived);
        var leaveType = await LoadLeaveTypeAsync(leaveTypeId, employee.OrganizationId, cancellationToken);
        var unit = leaveType.Unit;

        var reason = LeaveAdjustmentRules.NormaliseReason(request.Reason);
        LeaveAdjustmentRules.ValidateAmount(request.Amount, unit);

        var today = Today();
        var (leaveYear, latestReset) = await LeaveYearContextAsync(employee.OrganizationId, today, cancellationToken);

        // Tracked: an existing balance row is part of the save, so its row version is checked.
        var balance = await _balanceRepository.GetQueryable()
            .FirstOrDefaultAsync(x => x.EmployeeId == employeeId && x.LeaveTypeId == leaveTypeId, cancellationToken);
        var historyStart = balance is null ? null : await HistoryStartAsync(balance.Id, cancellationToken);

        var effectiveDate = request.EffectiveDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        LeaveAdjustmentRules.ValidateEffectiveDate(effectiveDate, today, leaveYear.Start, historyStart, employee.DateJoined);

        var now = UtcNow();
        var isNew = balance is null;
        if (balance is null)
        {
            if (type == LeaveLedgerEntryType.Adjustment)
                throw new BusinessRuleException(LeaveAdjustmentMessages.NoBalanceYet(leaveType.Name));
            if (!leaveType.IsActive)
                throw new BusinessRuleException(LeaveAdjustmentMessages.LeaveTypeInactive);

            balance = new LeaveBalance
            {
                OrganizationId = employee.OrganizationId,
                EmployeeId = employeeId,
                LeaveTypeId = leaveTypeId,
                OpeningBalance = 0,
                AccruedAmount = 0,
                UsedAmount = 0,
                AdjustedAmount = 0,
                CarryForwardAmount = 0,
                BalanceAsOfUtc = effectiveDate.Date,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };
        }
        else
        {
            if (!await LedgerAgreesAsync(balance, cancellationToken))
                throw new BusinessRuleException(LeaveAdjustmentMessages.HistoryNotComplete);

            if (type == LeaveLedgerEntryType.ManualOpening
                && await LiveOpeningAsync(balance.Id, leaveYear.Start, cancellationToken) is { } opening)
            {
                throw new BusinessRuleException(LeaveAdjustmentMessages.OpeningExists(opening.RecordedAtUtc));
            }
        }

        var before = decimal.Round(LeaveBalanceMath.Available(balance), 2);
        var after = before + request.Amount;
        LeaveAdjustmentRules.EnsureNegativeConfirmed(after, request.AllowNegativeBalance, unit);

        var entry = LeaveLedgerWriter.Manual(
            balance,
            type,
            request.Amount,
            effectiveDate,
            reason,
            linked?.Id,
            before,
            after,
            request.AllowNegativeBalance,
            now,
            _identityContext.GetCurrent()?.UserId);

        if (type == LeaveLedgerEntryType.ManualOpening)
            balance.OpeningBalance += request.Amount;
        else
            balance.AdjustedAmount += request.Amount;
        balance.UpdatedAtUtc = now;

        if (isNew)
            await _balanceRepository.AddAsync(balance, cancellationToken);
        else
            _balanceRepository.Update(balance);
        TouchLatestReset(latestReset);

        await _ledgerRepository.AddAsync(entry, cancellationToken);
        await SaveAsync(cancellationToken);

        var what = type == LeaveLedgerEntryType.ManualOpening ? "Opening balance" : "Adjustment";
        return Result(what, leaveType.Name, before, after, unit);
    }

    private async Task EnsureLeaveAdminAsync(CancellationToken cancellationToken)
    {
        if (!await _leaveAdminAccess.IsLeaveAdminAsync(cancellationToken))
            throw new BusinessRuleException(LeaveAccessMessages.Denied);
    }

    private async Task<Employee> LoadEmployeeAsync(int employeeId, CancellationToken cancellationToken)
        => await _employeeRepository.GetQueryable()
               .AsNoTracking()
               .FirstOrDefaultAsync(x => x.Id == employeeId, cancellationToken)
           ?? throw new BusinessRuleException(LeaveAdjustmentMessages.EmployeeNotFound);

    private async Task<LeaveType> LoadLeaveTypeAsync(int leaveTypeId, int organizationId, CancellationToken cancellationToken)
        => await _leaveTypeRepository.GetQueryable()
               .AsNoTracking()
               .FirstOrDefaultAsync(x => x.Id == leaveTypeId && x.OrganizationId == organizationId, cancellationToken)
           ?? throw new BusinessRuleException(LeaveAdjustmentMessages.LeaveTypeNotFound);

    /// <summary>The current leave year from the organisation's live (not voided) year resets (requirements §4.3).</summary>
    private async Task<LeaveAccrualPeriod> CurrentLeaveYearAsync(int organizationId, DateTime today, CancellationToken cancellationToken)
        => (await LeaveYearContextAsync(organizationId, today, cancellationToken)).Year;

    /// <summary>The current leave year and the latest live reset it relies on (null when none is recorded).</summary>
    private async Task<(LeaveAccrualPeriod Year, LeaveAccrualRun? LatestReset)> LeaveYearContextAsync(
        int organizationId,
        DateTime today,
        CancellationToken cancellationToken)
    {
        var resets = await _runRepository.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId && x.RunKind == LeaveAccrualRunKind.YearReset && x.VoidedAtUtc == null)
            .ToListAsync(cancellationToken);
        var latest = resets.OrderByDescending(x => x.PeriodStartDate).FirstOrDefault();
        return (LeaveAdjustmentRules.CurrentLeaveYear(resets.Select(x => x.PeriodStartDate), today), latest);
    }

    /// <summary>
    /// Review C1: a change that relies on the latest reset touches that run's row version, so a void of the reset
    /// saving at the same moment makes one of the two a 409 (a new balance has no row version of its own to clash on).
    /// </summary>
    private void TouchLatestReset(LeaveAccrualRun? latestReset)
    {
        if (latestReset is not null)
            _runRepository.Update(latestReset);
    }

    /// <summary>Requirements §4.7: the stored available amount (2 decimals) equals the sum of the balance's entries.</summary>
    private async Task<bool> LedgerAgreesAsync(LeaveBalance balance, CancellationToken cancellationToken)
    {
        var total = await EntriesOf(balance.Id).SumAsync(x => x.Amount, cancellationToken);
        return decimal.Round(LeaveBalanceMath.Available(balance), 2) == total;
    }

    /// <summary>The effective date of the balance's B17 backfill opening (type 1 only), if it has one.</summary>
    private Task<DateTime?> HistoryStartAsync(int balanceId, CancellationToken cancellationToken)
        => EntriesOf(balanceId)
            .Where(x => x.EntryType == LeaveLedgerEntryType.Opening)
            .Select(x => (DateTime?)x.EffectiveDate)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>A manual opening dated in the current leave year that has not been reversed (requirements §4.4).</summary>
    private async Task<LeaveLedgerEntry?> LiveOpeningAsync(int balanceId, DateTime leaveYearStart, CancellationToken cancellationToken)
    {
        var openings = await EntriesOf(balanceId)
            .Where(x => x.EntryType == LeaveLedgerEntryType.ManualOpening && x.EffectiveDate >= leaveYearStart)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        if (openings.Count == 0)
            return null;

        var reversed = await ReversedOnAsync(balanceId, cancellationToken);
        return openings.FirstOrDefault(x => !reversed.ContainsKey(x.Id));
    }

    /// <summary>When each reversed entry of the balance was reversed, by the reversed entry's id.</summary>
    private async Task<Dictionary<long, DateTime>> ReversedOnAsync(int balanceId, CancellationToken cancellationToken)
    {
        var rows = await EntriesOf(balanceId)
            .Where(x => x.ReversesEntryId != null)
            .Select(x => new { ReversesEntryId = x.ReversesEntryId!.Value, x.RecordedAtUtc })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(x => x.ReversesEntryId)
            .ToDictionary(g => g.Key, g => g.Min(x => x.RecordedAtUtc));
    }

    /// <summary>The leave admins' names for the listed entries, by employee id (names only, never ids, reach the screen).</summary>
    private async Task<Dictionary<int, string>> NamesAsync(IReadOnlyList<LeaveLedgerEntry> entries, CancellationToken cancellationToken)
    {
        var ids = entries
            .Select(LeaveLedgerDescriber.PersonEmployeeId)
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .Distinct()
            .ToList();
        if (ids.Count == 0)
            return new Dictionary<int, string>();

        var rows = await _employeeRepository.GetQueryable()
            .AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.FirstName, x.LastName })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(x => x.Id, x => $"{x.FirstName} {x.LastName}".Trim());
    }

    private IQueryable<LeaveLedgerEntry> EntriesOf(int balanceId)
        => _ledgerRepository.GetQueryable().AsNoTracking().Where(x => x.LeaveBalanceId == balanceId);

    /// <summary>One save for the entry and the balance (requirements §4.7). A clash is a 409; anything else is a fault.</summary>
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _balanceRepository.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException(LeaveAdjustmentMessages.BalanceConflict);
        }
        catch (DbUpdateException ex) when (NamesIndex(ex, LeaveBalanceConfiguration.EmployeeLeaveTypeIndexName))
        {
            // Someone created the same balance at the same moment (manual opening on a new balance).
            throw new BusinessRuleException(LeaveAdjustmentMessages.BalanceConflict);
        }
        catch (DbUpdateException ex) when (NamesIndex(ex, LeaveLedgerEntryConfiguration.ReversesIndexName))
        {
            // Two reversals of the same entry at the same moment: one reversal per entry.
            throw new BusinessRuleException(LeaveAdjustmentMessages.BalanceConflict);
        }
    }

    private static LeaveBalanceChangeResultResponseModel Result(
        string what,
        string leaveTypeName,
        decimal before,
        decimal after,
        LeaveUnit unit)
        => new()
        {
            Message = LeaveAdjustmentMessages.Saved(what, leaveTypeName, after, unit),
            BalanceBefore = before,
            BalanceBeforeText = LeaveAmountText.Total(before, unit),
            BalanceAfter = after,
            BalanceAfterText = LeaveAmountText.Total(after, unit),
        };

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

    private DateTime Today() => DateTime.SpecifyKind(UtcNow().Date, DateTimeKind.Utc);
}
