using System.Globalization;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.EmployeePortal;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using Pukar.Shared;

namespace EMS.Application.Services.Leave;

/// <summary>
/// B18: explains one leave balance from its ledger entries (B17). Read only: every query is untracked and nothing is
/// saved. The access check runs before any data is read, so a caller without access always gets 403 and cannot probe
/// which ids exist. Lines are oldest first and the running total ends at the balance (requirements §5 to §7).
/// </summary>
public sealed class LeaveBalanceExplanationService : ILeaveBalanceExplanationService
{
    /// <summary>At most this many lines are returned; older ones are folded into the brought-forward amount.</summary>
    public const int MaxLines = 500;

    private readonly ILeaveEmployeeAccessService _leaveEmployeeAccess;
    private readonly ILinkedEmployeeService _linkedEmployeeService;
    private readonly IBaseRepository<Employee> _employeeRepository;
    private readonly ILeaveTypeRepository _leaveTypeRepository;
    private readonly ILeaveBalanceRepository _balanceRepository;
    private readonly ILeaveLedgerRepository _ledgerRepository;
    private readonly IBaseRepository<LeaveAccrualRun> _runRepository;
    private readonly TimeProvider _timeProvider;

    public LeaveBalanceExplanationService(
        ILeaveEmployeeAccessService leaveEmployeeAccess,
        ILinkedEmployeeService linkedEmployeeService,
        IBaseRepository<Employee> employeeRepository,
        ILeaveTypeRepository leaveTypeRepository,
        ILeaveBalanceRepository balanceRepository,
        ILeaveLedgerRepository ledgerRepository,
        IBaseRepository<LeaveAccrualRun> runRepository,
        TimeProvider timeProvider)
    {
        _leaveEmployeeAccess = leaveEmployeeAccess;
        _linkedEmployeeService = linkedEmployeeService;
        _employeeRepository = employeeRepository;
        _leaveTypeRepository = leaveTypeRepository;
        _balanceRepository = balanceRepository;
        _ledgerRepository = ledgerRepository;
        _runRepository = runRepository;
        _timeProvider = timeProvider;
    }

    public async Task<LeaveBalanceExplanationResponseModel> GetMineAsync(
        int leaveTypeId,
        string? leaveYear,
        CancellationToken cancellationToken = default)
    {
        var linked = await _linkedEmployeeService.TryGetLinkedEmployeeAsync(cancellationToken)
                     ?? throw new BusinessRuleException(LeaveAccessMessages.Denied);

        return await BuildAsync(linked.Id, leaveTypeId, ParseSelection(leaveYear), viewerIsEmployee: true, cancellationToken);
    }

    public async Task<LeaveBalanceExplanationResponseModel> GetForEmployeeAsync(
        int employeeId,
        int leaveTypeId,
        string? leaveYear,
        CancellationToken cancellationToken = default)
    {
        await _leaveEmployeeAccess.EnsureCanViewEmployeeLeaveAsync(employeeId, cancellationToken);

        var selection = ParseSelection(leaveYear);
        var linked = await _linkedEmployeeService.TryGetLinkedEmployeeAsync(cancellationToken);
        return await BuildAsync(employeeId, leaveTypeId, selection, linked?.Id == employeeId, cancellationToken);
    }

    private async Task<LeaveBalanceExplanationResponseModel> BuildAsync(
        int employeeId,
        int leaveTypeId,
        YearSelection selection,
        bool viewerIsEmployee,
        CancellationToken cancellationToken)
    {
        var employee = await _employeeRepository.GetQueryable()
                           .AsNoTracking()
                           .Where(x => x.Id == employeeId)
                           .Select(x => new { x.OrganizationId, x.FirstName, x.LastName })
                           .FirstOrDefaultAsync(cancellationToken)
                       ?? throw new BusinessRuleException(LeaveBalanceExplanationMessages.EmployeeNotFound);

        var leaveType = await _leaveTypeRepository.GetQueryable()
                            .AsNoTracking()
                            .Where(x => x.Id == leaveTypeId && x.OrganizationId == employee.OrganizationId)
                            .Select(x => new { x.Name, x.Unit })
                            .FirstOrDefaultAsync(cancellationToken)
                        ?? throw new BusinessRuleException(LeaveBalanceExplanationMessages.LeaveTypeNotFound);

        var balance = await _balanceRepository.GetQueryable()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.EmployeeId == employeeId && x.LeaveTypeId == leaveTypeId, cancellationToken);

        var resetStarts = await _runRepository.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == employee.OrganizationId && x.RunKind == LeaveAccrualRunKind.YearReset)
            .Select(x => x.AsOfDate)
            .ToListAsync(cancellationToken);

        var unit = leaveType.Unit;
        var calendar = new LeaveYearCalendar(resetStarts);
        var today = _timeProvider.GetUtcNow().UtcDateTime.Date;

        var items = new List<Item>();
        var available = 0m;
        var status = LeaveBalanceExplanationStatus.NoBalance;
        string? message = LeaveBalanceExplanationMessages.NoBalance(leaveType.Name);

        if (balance is not null)
        {
            available = decimal.Round(LeaveBalanceMath.Available(balance), 2);
            var entries = await _ledgerRepository.GetQueryable()
                .Where(x => x.LeaveBalanceId == balance.Id)
                .ToListAsync(cancellationToken);
            entries = entries
                .OrderBy(x => x.EffectiveDate.Date)
                .ThenBy(x => x.EntryType == LeaveLedgerEntryType.Opening ? 0 : 1)
                .ThenBy(x => x.Id)
                .ToList();

            var reviewerNames = await ReviewerNamesAsync(entries, cancellationToken);
            foreach (var entry in entries)
            {
                var text = LeaveLedgerDescriber.Describe(
                    entry,
                    unit,
                    id => reviewerNames.GetValueOrDefault(id),
                    viewerIsEmployee);
                items.Add(new Item(entry.EffectiveDate.Date, entry.Amount, text));
            }

            var ledgerTotal = entries.Sum(x => x.Amount);
            if (ledgerTotal == available)
            {
                status = LeaveBalanceExplanationStatus.Ready;
                message = null;
            }
            else if (entries.Any(x => x.EntryType == LeaveLedgerEntryType.Opening))
            {
                status = LeaveBalanceExplanationStatus.DoesNotAddUp;
                message = LeaveBalanceExplanationMessages.DoesNotAddUp(ledgerTotal, available, unit);
            }
            else
            {
                // The backfill has not been run: one synthetic line makes the running total still end at the balance.
                status = LeaveBalanceExplanationStatus.HistoryNotStarted;
                message = LeaveBalanceExplanationMessages.HistoryNotStarted(available, unit, viewerIsEmployee);
                var date = entries.Count > 0 ? entries[0].EffectiveDate.Date : balance.BalanceAsOfUtc.Date;
                items.Insert(0, new Item(
                    date,
                    available - ledgerTotal,
                    new LeaveLedgerLineText(
                        LeaveLedgerDescriber.NotYetItemisedType,
                        LeaveLedgerDescriber.NotYetItemisedLabel,
                        LeaveLedgerDescriber.NotYetItemisedDescription,
                        null)));
            }
        }

        var years = YearOptions(calendar, today, items);
        var selected = Resolve(selection, calendar, years);

        // Lines in the selected year; everything before it is brought forward, everything after it is left out.
        var shown = items.Where(x => selected.Contains(x.Date)).ToList();
        var earlier = items.Where(x => selected.From.HasValue && x.Date < selected.From.Value).ToList();
        var broughtForward = earlier.Sum(x => x.Amount);
        var foldedCount = earlier.Count;
        var truncated = false;
        if (shown.Count > MaxLines)
        {
            var fold = shown.Count - MaxLines;
            broughtForward += shown.Take(fold).Sum(x => x.Amount);
            foldedCount += fold;
            shown = shown.Skip(fold).ToList();
            truncated = true;
        }

        var lines = new List<LeaveBalanceExplanationLineResponseModel>(shown.Count);
        var running = broughtForward;
        foreach (var item in shown)
        {
            running += item.Amount;
            lines.Add(new LeaveBalanceExplanationLineResponseModel
            {
                Date = DateOnly.FromDateTime(item.Date),
                DateText = LeaveAmountText.Date(item.Date),
                EntryType = item.Text.EntryType,
                EntryLabel = item.Text.EntryLabel,
                Description = item.Text.Description,
                Amount = item.Amount,
                AmountText = LeaveAmountText.Signed(item.Amount, unit),
                RunningTotal = running,
                RunningTotalText = LeaveAmountText.Total(running, unit),
                Note = item.Text.Note,
            });
        }

        string? broughtForwardText = null;
        if (truncated)
            broughtForwardText = LeaveBalanceExplanationMessages.EarlierEntries(foldedCount, broughtForward, unit);
        else if (broughtForward != 0)
            broughtForwardText = LeaveBalanceExplanationMessages.BroughtForwardLabel;

        return new LeaveBalanceExplanationResponseModel
        {
            EmployeeName = $"{employee.FirstName} {employee.LastName}".Trim(),
            LeaveTypeName = leaveType.Name,
            UnitLabel = LeaveAmountText.UnitWord(unit),
            Status = status,
            Message = message,
            CurrentBalance = available,
            CurrentBalanceText = LeaveAmountText.Total(available, unit),
            LeaveYear = new LeaveBalanceExplanationYearResponseModel
            {
                Value = selected.Value,
                Label = selected.Label,
                IsCurrent = selected.IsCurrent,
            },
            LeaveYears = years
                .Select(x => new LeaveBalanceExplanationYearResponseModel
                {
                    Value = x.Value,
                    Label = x.IsCurrent ? x.Label + LeaveBalanceExplanationMessages.ThisYearSuffix : x.Label,
                    IsCurrent = x.IsCurrent,
                })
                .ToList(),
            BroughtForward = broughtForward,
            BroughtForwardText = broughtForwardText,
            BroughtForwardAmountText = broughtForwardText is null ? null : LeaveAmountText.Total(broughtForward, unit),
            Lines = lines,
            ClosingTotal = running,
            ClosingTotalText = LeaveAmountText.Total(running, unit),
            LinesTruncated = truncated,
        };
    }

    /// <summary>Reviewer names for the Taken entries, by employee id (names only ever reach the response).</summary>
    private async Task<Dictionary<int, string>> ReviewerNamesAsync(
        IReadOnlyList<LeaveLedgerEntry> entries,
        CancellationToken cancellationToken)
    {
        var ids = entries
            .Select(LeaveLedgerDescriber.ReviewerEmployeeId)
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

    /// <summary>
    /// The leave years to offer, newest first: the current year, every other year with at least one line, the
    /// "Before …" option when lines fall before the first recorded reset, and "All entries" (requirements §6.2).
    /// </summary>
    private static List<YearOption> YearOptions(LeaveYearCalendar calendar, DateTime today, IReadOnlyList<Item> items)
    {
        var current = YearOptionFor(calendar, today, LeaveBalanceExplanationMessages.CurrentValue, isCurrent: true);
        var options = new List<YearOption> { current };

        var otherStarts = items
            .Select(x => calendar.YearContaining(x.Date))
            .Where(x => x.HasValue && x.Value.Start != current.From)
            .Select(x => x!.Value)
            .Distinct()
            .OrderByDescending(x => x.Start);
        foreach (var year in otherStarts)
            options.Add(new YearOption(Day(year.Start), YearLabel(year), year.Start, year.End, IsCurrent: false));

        if (current.From.HasValue
            && calendar.FirstResetStart is { } firstReset
            && items.Any(x => x.Date < firstReset))
        {
            options.Add(BeforeOption(firstReset, isCurrent: false));
        }

        options.Add(new YearOption(
            LeaveBalanceExplanationMessages.AllValue, LeaveBalanceExplanationMessages.AllLabel, null, null, IsCurrent: false));
        return options;
    }

    private static YearOption YearOptionFor(LeaveYearCalendar calendar, DateTime date, string value, bool isCurrent)
    {
        var year = calendar.YearContaining(date);
        if (year is { } span)
            return new YearOption(value, YearLabel(span), span.Start, span.End, isCurrent);

        // Only when the date is before the first recorded reset (for example a reset recorded ahead of time).
        return BeforeOption(calendar.FirstResetStart!.Value, isCurrent) with { Value = value };
    }

    private static YearOption BeforeOption(DateTime firstResetStart, bool isCurrent)
        => new(
            LeaveBalanceExplanationMessages.BeforeValue,
            LeaveBalanceExplanationMessages.Before(firstResetStart),
            null,
            firstResetStart.AddDays(-1),
            isCurrent);

    private static YearOption Resolve(YearSelection selection, LeaveYearCalendar calendar, IReadOnlyList<YearOption> options)
    {
        var current = options[0];
        switch (selection.Kind)
        {
            case SelectionKind.Current:
                return current;
            case SelectionKind.All:
                return options[^1];
            case SelectionKind.Before:
                if (calendar.FirstResetStart is not { } firstReset)
                    throw new BusinessRuleException(LeaveBalanceExplanationMessages.LeaveYearNotRecognised);
                return current.Value == LeaveBalanceExplanationMessages.CurrentValue && current.From is null
                    ? current
                    : BeforeOption(firstReset, isCurrent: false);
            default:
                var start = selection.Start!.Value;
                if (calendar.YearContaining(start) is not { } year || year.Start != start)
                    throw new BusinessRuleException(LeaveBalanceExplanationMessages.LeaveYearNotRecognised);
                if (current.From == year.Start)
                    return current;
                return new YearOption(Day(year.Start), YearLabel(year), year.Start, year.End, IsCurrent: false);
        }
    }

    private static YearSelection ParseSelection(string? leaveYear)
    {
        var value = leaveYear?.Trim();
        if (string.IsNullOrEmpty(value) || value.Equals(LeaveBalanceExplanationMessages.CurrentValue, StringComparison.OrdinalIgnoreCase))
            return new YearSelection(SelectionKind.Current, null);
        if (value.Equals(LeaveBalanceExplanationMessages.AllValue, StringComparison.OrdinalIgnoreCase))
            return new YearSelection(SelectionKind.All, null);
        if (value.Equals(LeaveBalanceExplanationMessages.BeforeValue, StringComparison.OrdinalIgnoreCase))
            return new YearSelection(SelectionKind.Before, null);
        if (DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
            return new YearSelection(SelectionKind.Start, start.Date);

        throw new BusinessRuleException(LeaveBalanceExplanationMessages.LeaveYearNotRecognised);
    }

    private static string YearLabel(LeaveAccrualPeriod year) => LeaveAmountText.YearRange(year.Start, year.End);

    private static string Day(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private enum SelectionKind
    {
        Current,
        All,
        Before,
        Start,
    }

    private sealed record YearSelection(SelectionKind Kind, DateTime? Start);

    /// <summary>One line before running totals: the date, the signed amount and its text.</summary>
    private sealed record Item(DateTime Date, decimal Amount, LeaveLedgerLineText Text);

    /// <summary>A leave year the caller can pick. A null <see cref="From"/> or <see cref="To"/> is open-ended.</summary>
    private sealed record YearOption(string Value, string Label, DateTime? From, DateTime? To, bool IsCurrent)
    {
        public bool Contains(DateTime date)
            => (!From.HasValue || date >= From.Value) && (!To.HasValue || date <= To.Value);
    }
}
