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
/// B17 consistency check and backfill. The check is read only and is not a start-up or health check: it scans every
/// balance, and a difference needs a person, not a restart. The backfill is admin-triggered (never a migration step) so
/// the doubled balances from the old year reset can be reviewed first; it only inserts opening entries.
/// </summary>
public sealed class LeaveLedgerService : ILeaveLedgerService
{
    /// <summary>At most this many differing balances are listed in a consistency report.</summary>
    public const int MaxReportItems = 500;

    private readonly ILeaveBalanceRepository _balanceRepository;
    private readonly ILeaveLedgerRepository _ledgerRepository;
    private readonly IIdentityContext _identityContext;
    private readonly TimeProvider _timeProvider;

    public LeaveLedgerService(
        ILeaveBalanceRepository balanceRepository,
        ILeaveLedgerRepository ledgerRepository,
        IIdentityContext identityContext,
        TimeProvider timeProvider)
    {
        _balanceRepository = balanceRepository;
        _ledgerRepository = ledgerRepository;
        _identityContext = identityContext;
        _timeProvider = timeProvider;
    }

    public async Task<LeaveLedgerConsistencyReportResponseModel> CheckConsistencyAsync(
        int? organizationId,
        CancellationToken cancellationToken = default)
    {
        ValidateOrganization(organizationId);
        var checkedAt = _timeProvider.GetUtcNow().UtcDateTime;

        var balances = await BalanceRowsAsync(organizationId, cancellationToken);
        var totals = await LedgerTotalsAsync(organizationId, cancellationToken);

        var differences = new List<LeaveLedgerConsistencyItemResponseModel>();
        foreach (var row in balances)
        {
            totals.TryGetValue(row.Id, out var total);
            var stored = decimal.Round(row.Available, 2);
            var ledgerTotal = total?.Total ?? 0m;
            if (stored == ledgerTotal)
                continue;

            var hasOpening = total?.HasOpening ?? false;
            differences.Add(new LeaveLedgerConsistencyItemResponseModel
            {
                BalanceId = row.Id,
                OrganizationId = row.OrganizationId,
                EmployeeId = row.EmployeeId,
                EmployeeNumber = row.EmployeeNumber,
                EmployeeName = row.EmployeeName,
                LeaveTypeId = row.LeaveTypeId,
                LeaveTypeName = row.LeaveTypeName,
                StoredBalance = stored,
                LedgerTotal = ledgerTotal,
                Difference = stored - ledgerTotal,
                HasOpeningEntry = hasOpening,
                LooksDoubledFromOldReset = row.LooksDoubled,
                Problem = hasOpening ? LeaveLedgerMessages.ProblemDifference : LeaveLedgerMessages.ProblemNoOpeningEntry,
            });
        }

        return new LeaveLedgerConsistencyReportResponseModel
        {
            CheckedAtUtc = checkedAt,
            BalancesChecked = balances.Count,
            BalancesMatching = balances.Count - differences.Count,
            BalancesWithDifference = differences.Count,
            ItemsTruncated = differences.Count > MaxReportItems,
            Items = differences.Take(MaxReportItems).ToList(),
        };
    }

    public async Task<LeaveLedgerBackfillResultResponseModel> BackfillAsync(
        LeaveLedgerBackfillRequestModel request,
        CancellationToken cancellationToken = default)
    {
        ValidateOrganization(request.OrganizationId);
        var organizationId = request.OrganizationId;
        var accepted = request.AcceptFlaggedBalanceIds?.ToHashSet() ?? new HashSet<int>();
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var userId = _identityContext.GetCurrent()?.UserId;

        // Tracked (no Include, so marking a balance modified touches only that row).
        var balanceQuery = _balanceRepository.GetQueryable();
        if (organizationId.HasValue)
            balanceQuery = balanceQuery.Where(x => x.OrganizationId == organizationId.Value);
        var balances = await balanceQuery.OrderBy(x => x.Id).ToListAsync(cancellationToken);

        var names = (await BalanceRowsAsync(organizationId, cancellationToken)).ToDictionary(x => x.Id);
        var totals = await LedgerTotalsAsync(organizationId, cancellationToken);

        var result = new LeaveLedgerBackfillResultResponseModel { DryRun = request.DryRun, BalancesExamined = balances.Count };
        var flaggedSkipped = new List<LeaveLedgerFlaggedBalanceResponseModel>();
        var flaggedAccepted = new List<LeaveLedgerFlaggedBalanceResponseModel>();

        foreach (var balance in balances)
        {
            totals.TryGetValue(balance.Id, out var total);

            // 1. Already done.
            if (total?.HasOpening == true)
            {
                result.AlreadyHadOpening++;
                continue;
            }

            // 2. The old reset's doubling fingerprint: list it and wait for a decision, unless accepted by id.
            var available = decimal.Round(LeaveBalanceMath.Available(balance), 2);
            var looksDoubled = LeaveLedgerWriter.LooksDoubledFromOldReset(balance);
            string? note = null;
            // B19 review C2: a balance with manual entries agreed with its ledger when they were written, so it is not
            // the old reset bug and is never held back.
            if (looksDoubled && total?.HasManual != true)
            {
                var flagged = Flagged(balance, available, names.GetValueOrDefault(balance.Id));
                if (!accepted.Contains(balance.Id))
                {
                    flaggedSkipped.Add(flagged);
                    continue;
                }

                flaggedAccepted.Add(flagged);
                note = LeaveLedgerMessages.FlaggedAcceptedNote;
            }

            // 3. Entries written since the deploy are already counted, so the opening is only what they do not explain.
            var existing = total?.Total ?? 0m;
            var opening = available - existing;
            if (total is not null && opening == 0)
            {
                result.NotNeeded++;
                continue;
            }

            // 4. The opening sits before every existing entry (shown first) and never after the backfill date.
            result.OpeningEntriesCreated++;
            if (request.DryRun)
                continue;

            var today = now.Date;
            var effectiveDate = total is not null && total.EarliestEffectiveDate < today ? total.EarliestEffectiveDate : today;
            await _ledgerRepository.AddAsync(
                LeaveLedgerWriter.Opening(balance, opening, effectiveDate, existing, looksDoubled, note, now, userId),
                cancellationToken);

            // D5: the balance row is part of the save (values unchanged), so its RowVersion is checked with the entry.
            _balanceRepository.Update(balance);
        }

        result.FlaggedSkipped = flaggedSkipped;
        result.FlaggedAccepted = flaggedAccepted;
        if (request.DryRun)
            return result;

        if (result.OpeningEntriesCreated > 0)
            await SaveBackfillAsync(cancellationToken);

        var after = await CheckConsistencyAsync(organizationId, cancellationToken);
        result.ConsistencyAfter = new LeaveLedgerConsistencySummaryResponseModel
        {
            CheckedAtUtc = after.CheckedAtUtc,
            BalancesChecked = after.BalancesChecked,
            BalancesMatching = after.BalancesMatching,
            BalancesWithDifference = after.BalancesWithDifference,
        };
        return result;
    }

    private async Task SaveBackfillAsync(CancellationToken cancellationToken)
    {
        // One save for the whole run: all openings or none (the B12 pattern).
        try
        {
            await _balanceRepository.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException(LeaveLedgerMessages.BackfillConflict);
        }
        catch (DbUpdateException ex) when (NamesIndex(ex, LeaveLedgerEntryConfiguration.OpeningIndexName))
        {
            // Another backfill wrote an opening for the same balance at the same moment.
            throw new BusinessRuleException(LeaveLedgerMessages.BackfillConflict);
        }

        // Any other DbUpdateException (check constraint, trigger, foreign key) is a fault and reaches the API as a 500.
    }

    private static void ValidateOrganization(int? organizationId)
    {
        if (organizationId.HasValue && organizationId.Value <= 0)
            throw new BusinessRuleException(LeaveLedgerMessages.InvalidOrganizationId);
    }

    private static LeaveLedgerFlaggedBalanceResponseModel Flagged(LeaveBalance balance, decimal available, BalanceRow? row)
        => new()
        {
            BalanceId = balance.Id,
            OrganizationId = balance.OrganizationId,
            EmployeeNumber = row?.EmployeeNumber ?? string.Empty,
            EmployeeName = row?.EmployeeName ?? string.Empty,
            LeaveTypeName = row?.LeaveTypeName ?? string.Empty,
            OpeningBalance = balance.OpeningBalance,
            CarryForwardAmount = balance.CarryForwardAmount,
            AvailableNow = available,
            AvailableIfCorrected = available - balance.OpeningBalance,
        };

    /// <summary>Every balance in scope with its available amount and the names a report needs (read only).</summary>
    private async Task<List<BalanceRow>> BalanceRowsAsync(int? organizationId, CancellationToken cancellationToken)
    {
        var query = _balanceRepository.GetQueryable().AsNoTracking();
        if (organizationId.HasValue)
            query = query.Where(x => x.OrganizationId == organizationId.Value);

        var rows = await query
            .OrderBy(x => x.OrganizationId)
            .ThenBy(x => x.EmployeeId)
            .ThenBy(x => x.LeaveTypeId)
            .Select(x => new
            {
                x.Id,
                x.OrganizationId,
                x.EmployeeId,
                x.LeaveTypeId,
                x.OpeningBalance,
                x.AccruedAmount,
                x.UsedAmount,
                x.AdjustedAmount,
                x.CarryForwardAmount,
                EmployeeNumber = x.Employee.EmployeeNumber,
                x.Employee.FirstName,
                x.Employee.LastName,
                LeaveTypeName = x.LeaveType.Name,
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(x =>
            {
                var balance = new LeaveBalance
                {
                    OpeningBalance = x.OpeningBalance,
                    AccruedAmount = x.AccruedAmount,
                    UsedAmount = x.UsedAmount,
                    AdjustedAmount = x.AdjustedAmount,
                    CarryForwardAmount = x.CarryForwardAmount,
                };
                return new BalanceRow(
                    x.Id,
                    x.OrganizationId,
                    x.EmployeeId,
                    x.LeaveTypeId,
                    LeaveBalanceMath.Available(balance),
                    LeaveLedgerWriter.LooksDoubledFromOldReset(balance),
                    x.EmployeeNumber,
                    $"{x.FirstName} {x.LastName}".Trim(),
                    x.LeaveTypeName);
            })
            .ToList();
    }

    /// <summary>Per balance: the sum of its entries, whether one is an opening, and the earliest effective date.</summary>
    private async Task<Dictionary<int, LedgerTotal>> LedgerTotalsAsync(int? organizationId, CancellationToken cancellationToken)
    {
        var query = _ledgerRepository.GetQueryable().AsNoTracking();
        if (organizationId.HasValue)
            query = query.Where(x => x.OrganizationId == organizationId.Value);

        var totals = await query
            .GroupBy(x => x.LeaveBalanceId)
            .Select(g => new
            {
                LeaveBalanceId = g.Key,
                Total = g.Sum(x => x.Amount),
                Openings = g.Sum(x => x.EntryType == LeaveLedgerEntryType.Opening ? 1 : 0),
                Earliest = g.Min(x => x.EffectiveDate),
                Manual = g.Sum(x => x.EntryType == LeaveLedgerEntryType.ManualOpening || x.EntryType == LeaveLedgerEntryType.Adjustment ? 1 : 0),
            })
            .ToListAsync(cancellationToken);

        return totals.ToDictionary(
            x => x.LeaveBalanceId,
            x => new LedgerTotal(x.Total, x.Openings > 0, x.Earliest.Date, x.Manual > 0));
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

    private sealed record BalanceRow(
        int Id,
        int OrganizationId,
        int EmployeeId,
        int LeaveTypeId,
        decimal Available,
        bool LooksDoubled,
        string EmployeeNumber,
        string EmployeeName,
        string LeaveTypeName);

    private sealed record LedgerTotal(decimal Total, bool HasOpening, DateTime EarliestEffectiveDate, bool HasManual);
}
