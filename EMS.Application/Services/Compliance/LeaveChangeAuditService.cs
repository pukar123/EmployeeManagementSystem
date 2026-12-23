using System.Globalization;
using EMS.Application.DTOs.Compliance;
using EMS.Application.Services.Employees;
using EMS.Application.Services.Integrations;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pukar.Shared;

namespace EMS.Application.Services.Compliance;

/// <summary>
/// B20 §6: the "Manual leave changes" audit view. Reads the ledger and runs tables (the source of truth), never the
/// audit trail JSON. Each source is queried newest first up to page × page size (at most 1,000) and counted, then the
/// two are merged in memory, so the number of round trips is fixed: 2 counts, 2 page queries, the reversed entries'
/// dates, the people's names and at most one User Management call. Reasons are never logged.
/// </summary>
public sealed class LeaveChangeAuditService : ILeaveChangeAuditService
{
    public const int DefaultDays = 30;
    public const int MaxRangeDays = 366;
    public const int MaxPageSize = 100;
    public const int MaxRows = 1000;
    public const int MaxPeople = 100;
    public const string UnknownUser = "Unknown user";

    private static readonly string[] Kinds = ["all", "manual", "opening", "adjustment", "reversal", "void"];

    private readonly ILeaveAdminAccessService _adminAccess;
    private readonly IBaseRepository<Organization> _organizations;
    private readonly ILeaveLedgerRepository _ledger;
    private readonly IBaseRepository<LeaveAccrualRun> _runs;
    private readonly IBaseRepository<Employee> _employees;
    private readonly ILeaveTypeRepository _leaveTypes;
    private readonly IEmployeeUserManagementGateway _gateway;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<LeaveChangeAuditService> _logger;

    public LeaveChangeAuditService(
        ILeaveAdminAccessService adminAccess,
        IBaseRepository<Organization> organizations,
        ILeaveLedgerRepository ledger,
        IBaseRepository<LeaveAccrualRun> runs,
        IBaseRepository<Employee> employees,
        ILeaveTypeRepository leaveTypes,
        IEmployeeUserManagementGateway gateway,
        TimeProvider timeProvider,
        ILogger<LeaveChangeAuditService> logger)
    {
        _adminAccess = adminAccess;
        _organizations = organizations;
        _ledger = ledger;
        _runs = runs;
        _employees = employees;
        _leaveTypes = leaveTypes;
        _gateway = gateway;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<LeaveChangeAuditPageResponseModel> GetPageAsync(
        LeaveChangeAuditQueryModel query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        await EnsureAdminAndOrganizationAsync(query.OrganizationId, cancellationToken);

        var (fromStart, toEnd) = DateRange(query.From, query.To);
        var kind = NormaliseKind(query.Kind);
        var search = NormaliseSearch(query.EmployeeSearch);
        if (query.Page < 1)
            throw new BusinessRuleException(ComplianceMessages.PageTooSmall);
        if (query.PageSize < 1 || query.PageSize > MaxPageSize)
            throw new BusinessRuleException(ComplianceMessages.PageSizeRange(MaxPageSize));
        if ((long)query.Page * query.PageSize > MaxRows)
            throw new BusinessRuleException(ComplianceMessages.NarrowTheDates);

        var take = query.Page * query.PageSize;
        var manual = ManualChanges(query.OrganizationId, fromStart, toEnd, kind, query.LeaveTypeId, query.RecordedByUserId, search);
        var voids = RunVoids(query.OrganizationId, fromStart, toEnd, kind, query.LeaveTypeId, query.RecordedByUserId, search);

        var manualCount = await manual.CountAsync(cancellationToken);
        var voidCount = await voids.CountAsync(cancellationToken);

        var manualRows = await manual
            .OrderByDescending(x => x.RecordedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(take)
            .Select(x => new ManualRow(
                x.Id,
                x.EntryType,
                x.Source,
                x.Amount,
                x.EffectiveDate,
                x.RecordedAtUtc,
                x.RecordedByUserId,
                x.Reason,
                x.ReversesEntryId,
                x.LeaveBalance.Employee.FirstName,
                x.LeaveBalance.Employee.LastName,
                x.LeaveBalance.Employee.EmployeeNumber,
                x.LeaveBalance.LeaveType.Name,
                x.LeaveBalance.LeaveType.Unit))
            .ToListAsync(cancellationToken);

        var voidRows = await voids
            .OrderByDescending(x => x.VoidedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(take)
            .Select(x => new VoidRow(
                x.Id,
                x.RunKind,
                x.PeriodStartDate,
                x.PeriodEndDate,
                x.VoidedAtUtc!.Value,
                x.VoidedByUserId,
                x.VoidReason,
                x.LeaveType != null ? x.LeaveType.Name : null))
            .ToListAsync(cancellationToken);

        // Newest first; on the same instant manual changes come before voids, then the higher id first.
        var merged = manualRows
            .Select(x => (When: x.RecordedAtUtc, Order: 0, Id: x.Id, Manual: (ManualRow?)x, Void: (VoidRow?)null))
            .Concat(voidRows.Select(x => (When: x.VoidedAtUtc, Order: 1, Id: (long)x.Id, Manual: (ManualRow?)null, Void: (VoidRow?)x)))
            .OrderByDescending(x => x.When)
            .ThenBy(x => x.Order)
            .ThenByDescending(x => x.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToList();

        var reversedIds = merged
            .Where(x => x.Manual?.ReversesEntryId is not null)
            .Select(x => x.Manual!.ReversesEntryId!.Value)
            .Distinct()
            .ToList();
        var reversedDates = reversedIds.Count == 0
            ? new Dictionary<long, DateTime>()
            : await _ledger.GetQueryable()
                .AsNoTracking()
                .Where(x => reversedIds.Contains(x.Id))
                .Select(x => new { x.Id, x.RecordedAtUtc })
                .ToDictionaryAsync(x => x.Id, x => x.RecordedAtUtc, cancellationToken);

        var userIds = merged
            .Select(x => x.Manual is not null ? x.Manual.RecordedByUserId : x.Void!.VoidedByUserId)
            .Where(x => x.HasValue)
            .Select(x => x!.Value)
            .Distinct()
            .ToList();
        var names = await PersonNamesAsync(userIds, cancellationToken);

        var items = merged
            .Select(x => x.Manual is not null
                ? ToItem(x.Manual, names, reversedDates)
                : ToItem(x.Void!, names))
            .ToList();

        var totalCount = manualCount + voidCount;
        _logger.LogInformation(
            "Manual leave changes read: {Count} rows of {TotalCount}, kind {Kind}, page {Page}.",
            items.Count,
            totalCount,
            kind,
            query.Page);

        return new LeaveChangeAuditPageResponseModel
        {
            Items = items,
            TotalCount = totalCount,
            Page = query.Page,
            PageSize = query.PageSize,
            IsCapped = totalCount > MaxRows,
            CapMessage = totalCount > MaxRows ? ComplianceMessages.CapMessage : null,
        };
    }

    public async Task<LeaveChangeAuditOptionsResponseModel> GetOptionsAsync(
        int organizationId,
        DateTime? from,
        DateTime? to,
        CancellationToken cancellationToken = default)
    {
        await EnsureAdminAndOrganizationAsync(organizationId, cancellationToken);
        var (fromStart, toEnd) = DateRange(from, to);

        var manualUsers = await ManualChanges(organizationId, fromStart, toEnd, "all", null, null, null)
            .Where(x => x.RecordedByUserId != null)
            .Select(x => x.RecordedByUserId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        var voidUsers = await RunVoids(organizationId, fromStart, toEnd, "all", null, null, null)
            .Where(x => x.VoidedByUserId != null)
            .Select(x => x.VoidedByUserId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        var userIds = manualUsers.Concat(voidUsers).Distinct().ToList();
        var names = await PersonNamesAsync(userIds, cancellationToken);

        var leaveTypes = await _leaveTypes.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId)
            .OrderBy(x => x.Name)
            .Select(x => new ComplianceOptionResponseModel { Value = x.Id, Label = x.Name })
            .ToListAsync(cancellationToken);

        return new LeaveChangeAuditOptionsResponseModel
        {
            People = userIds
                .Select(id => new ComplianceOptionResponseModel { Value = id, Label = names[id] })
                .OrderBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Value)
                .Take(MaxPeople)
                .ToList(),
            LeaveTypes = leaveTypes,
        };
    }

    /// <summary>The inclusive UTC date range as [start of from, start of the day after to). Defaults: the last 30 days.</summary>
    private (DateTime FromStart, DateTime ToEnd) DateRange(DateTime? from, DateTime? to)
    {
        var today = _timeProvider.GetUtcNow().UtcDateTime.Date;
        var toDate = (to ?? today).Date;
        var fromDate = (from ?? toDate.AddDays(-DefaultDays)).Date;
        if (fromDate > toDate)
            throw new BusinessRuleException(ComplianceMessages.FromAfterTo);
        if (toDate > today)
            throw new BusinessRuleException(ComplianceMessages.ToInFuture);
        if ((toDate - fromDate).TotalDays > MaxRangeDays)
            throw new BusinessRuleException(ComplianceMessages.RangeTooLong(MaxRangeDays));

        return (DateTime.SpecifyKind(fromDate, DateTimeKind.Utc), DateTime.SpecifyKind(toDate.AddDays(1), DateTimeKind.Utc));
    }

    private static string NormaliseKind(string? kind)
    {
        var normalised = string.IsNullOrWhiteSpace(kind) ? "all" : kind.Trim().ToLowerInvariant();
        if (!Kinds.Contains(normalised, StringComparer.Ordinal))
            throw new BusinessRuleException(ComplianceMessages.UnknownKind);
        return normalised;
    }

    private static string? NormaliseSearch(string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
            return null;

        var trimmed = search.Trim();
        if (trimmed.Length < 2 || trimmed.Length > 100)
            throw new BusinessRuleException(ComplianceMessages.EmployeeSearchLength);
        return trimmed.ToUpperInvariant();
    }

    private IQueryable<LeaveLedgerEntry> ManualChanges(
        int organizationId,
        DateTime fromStart,
        DateTime toEnd,
        string kind,
        int? leaveTypeId,
        int? recordedByUserId,
        string? search)
    {
        var query = _ledger.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId
                        && (x.Source == LeaveLedgerSource.ManualAdjustment || x.Source == LeaveLedgerSource.ManualReversal)
                        && x.RecordedAtUtc >= fromStart
                        && x.RecordedAtUtc < toEnd);

        query = kind switch
        {
            "opening" => query.Where(x => x.Source == LeaveLedgerSource.ManualAdjustment && x.EntryType == LeaveLedgerEntryType.ManualOpening),
            "adjustment" => query.Where(x => x.Source == LeaveLedgerSource.ManualAdjustment && x.EntryType == LeaveLedgerEntryType.Adjustment),
            "reversal" => query.Where(x => x.Source == LeaveLedgerSource.ManualReversal),
            "void" => query.Where(x => false),
            _ => query,
        };

        if (leaveTypeId is int typeId)
            query = query.Where(x => x.LeaveTypeId == typeId);
        if (recordedByUserId is int userId)
            query = query.Where(x => x.RecordedByUserId == userId);
        if (search is not null)
        {
            query = query.Where(x =>
                x.LeaveBalance.Employee.FirstName.ToUpper().Contains(search)
                || x.LeaveBalance.Employee.LastName.ToUpper().Contains(search)
                || (x.LeaveBalance.Employee.FirstName + " " + x.LeaveBalance.Employee.LastName).ToUpper().Contains(search)
                || x.LeaveBalance.Employee.EmployeeNumber.ToUpper().Contains(search));
        }

        return query;
    }

    private IQueryable<LeaveAccrualRun> RunVoids(
        int organizationId,
        DateTime fromStart,
        DateTime toEnd,
        string kind,
        int? leaveTypeId,
        int? recordedByUserId,
        string? search)
    {
        var query = _runs.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId
                        && x.VoidedAtUtc != null
                        && x.VoidedAtUtc >= fromStart
                        && x.VoidedAtUtc < toEnd);

        // A void is not a manual change, and it has no single employee, so an employee search leaves out every void.
        if (kind is not ("all" or "void") || search is not null)
            query = query.Where(x => false);
        // A year reset has no leave type, so a leave type filter leaves it out.
        if (leaveTypeId is int typeId)
            query = query.Where(x => x.LeaveTypeId == typeId);
        if (recordedByUserId is int userId)
            query = query.Where(x => x.VoidedByUserId == userId);

        return query;
    }

    /// <summary>
    /// §6.2 person name rule, for the given user ids only: the non-archived employee with that identity key, else the
    /// newest archived one, else the login's email (one batched call), else "Unknown user". Never an id.
    /// </summary>
    private async Task<Dictionary<int, string>> PersonNamesAsync(IReadOnlyList<int> userIds, CancellationToken cancellationToken)
    {
        var names = new Dictionary<int, string>();
        if (userIds.Count == 0)
            return names;

        var keys = userIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToList();
        var employees = await _employees.GetQueryable()
            .AsNoTracking()
            .Where(e => e.ExternalIdentityKey != null && keys.Contains(e.ExternalIdentityKey))
            .Select(e => new { e.ExternalIdentityKey, e.FirstName, e.LastName, e.IsArchived, e.ArchivedAtUtc })
            .ToListAsync(cancellationToken);

        foreach (var id in userIds)
        {
            var key = id.ToString(CultureInfo.InvariantCulture);
            var best = employees
                .Where(e => e.ExternalIdentityKey == key)
                .OrderBy(e => e.IsArchived)
                .ThenByDescending(e => e.ArchivedAtUtc)
                .FirstOrDefault();
            if (best is not null)
                names[id] = $"{best.FirstName} {best.LastName}".Trim();
        }

        var missing = userIds.Where(id => !names.ContainsKey(id)).ToList();
        if (missing.Count > 0)
        {
            IReadOnlyDictionary<int, EmployeeLinkedUserSnapshot> users;
            try
            {
                users = await _gateway.GetUsersByIdsAsync(missing, cancellationToken);
            }
            catch (UserManagementDependencyUnavailableException)
            {
                users = new Dictionary<int, EmployeeLinkedUserSnapshot>();
            }

            foreach (var id in missing)
            {
                names[id] = users.TryGetValue(id, out var user) && !string.IsNullOrWhiteSpace(user.Email)
                    ? user.Email
                    : UnknownUser;
            }
        }

        return names;
    }

    private static LeaveChangeAuditItemResponseModel ToItem(
        ManualRow row,
        IReadOnlyDictionary<int, string> names,
        IReadOnlyDictionary<long, DateTime> reversedDates)
    {
        var kindLabel = row.Source == LeaveLedgerSource.ManualReversal || row.EntryType == LeaveLedgerEntryType.Reversal
            ? "Reversal"
            : row.EntryType == LeaveLedgerEntryType.ManualOpening ? "Opening balance" : "Adjustment";

        string? note = null;
        if (row.ReversesEntryId is long reversedId)
        {
            note = reversedDates.TryGetValue(reversedId, out var recordedAt)
                ? $"Reverses a change recorded on {LeaveAmountText.Date(recordedAt.Date)}"
                : "Reverses an earlier change";
        }

        return new LeaveChangeAuditItemResponseModel
        {
            KindLabel = kindLabel,
            WhenText = ComplianceText.When(row.RecordedAtUtc),
            RecordedByName = Name(row.RecordedByUserId, names),
            EmployeeName = $"{row.FirstName} {row.LastName}".Trim(),
            EmployeeNumber = row.EmployeeNumber,
            LeaveTypeName = row.LeaveTypeName,
            AmountText = LeaveAmountText.Signed(row.Amount, row.Unit),
            EffectiveDateText = LeaveAmountText.Date(row.EffectiveDate.Date),
            Reason = row.Reason,
            Note = note,
        };
    }

    private static LeaveChangeAuditItemResponseModel ToItem(VoidRow row, IReadOnlyDictionary<int, string> names)
    {
        var isReset = row.RunKind == LeaveAccrualRunKind.YearReset;
        return new LeaveChangeAuditItemResponseModel
        {
            KindLabel = "Run voided",
            WhenText = ComplianceText.When(row.VoidedAtUtc),
            RecordedByName = Name(row.VoidedByUserId, names),
            EmployeeName = "Everyone in the run",
            EmployeeNumber = null,
            LeaveTypeName = isReset ? "All leave types" : row.LeaveTypeName ?? "Leave",
            AmountText = null,
            EffectiveDateText = isReset
                ? $"Year reset from {LeaveAmountText.Date(row.PeriodStartDate.Date)}"
                : $"Accrual for {new LeaveAccrualPeriod(row.PeriodStartDate.Date, row.PeriodEndDate.Date).Describe()}",
            Reason = row.VoidReason,
            Note = null,
        };
    }

    private static string Name(int? userId, IReadOnlyDictionary<int, string> names)
        => userId is int id && names.TryGetValue(id, out var name) ? name : UnknownUser;

    private async Task EnsureAdminAndOrganizationAsync(int organizationId, CancellationToken cancellationToken)
    {
        // Defence in depth behind the AdminAccess policy; refused before any query.
        if (!await _adminAccess.IsAdminAsync(cancellationToken))
            throw new BusinessRuleException(ComplianceMessages.Denied);

        if (!await _organizations.GetQueryable().AsNoTracking().AnyAsync(o => o.Id == organizationId, cancellationToken))
            throw new BusinessRuleException(ComplianceMessages.OrganizationNotFound);
    }

    private sealed record ManualRow(
        long Id,
        LeaveLedgerEntryType EntryType,
        LeaveLedgerSource Source,
        decimal Amount,
        DateTime EffectiveDate,
        DateTime RecordedAtUtc,
        int? RecordedByUserId,
        string? Reason,
        long? ReversesEntryId,
        string FirstName,
        string LastName,
        string EmployeeNumber,
        string LeaveTypeName,
        LeaveUnit Unit);

    private sealed record VoidRow(
        int Id,
        LeaveAccrualRunKind RunKind,
        DateTime PeriodStartDate,
        DateTime PeriodEndDate,
        DateTime VoidedAtUtc,
        int? VoidedByUserId,
        string? VoidReason,
        string? LeaveTypeName);
}
