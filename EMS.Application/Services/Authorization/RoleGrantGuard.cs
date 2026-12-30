using System.Globalization;
using System.Text.Json;
using EMS.Application.Services.Employees;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EMS.Application.Services.Authorization;

/// <summary>B28: see <see cref="IRoleGrantGuard"/>.</summary>
public sealed class RoleGrantGuard : IRoleGrantGuard
{
    /// <summary>Audit row entity name for a refused role change.</summary>
    public const string AuditEntityName = "EmployeeRoleGrant";

    /// <summary>Audit row action for a refused role change.</summary>
    public const string AuditRefusedAction = "Refused";

    /// <summary>Audit row key when the employee does not exist yet (R4).</summary>
    public const string NewEmployeeAuditKey = "new";

    private static readonly JsonSerializerOptions AuditJson = new(JsonSerializerDefaults.Web);

    private readonly IIdentityContext _identityContext;
    private readonly IAuditContextAccessor _auditContext;
    private readonly IBaseRepository<Menu> _menus;
    private readonly IBaseRepository<RoleKeyPermission> _roleKeyPermissions;
    private readonly IBaseRepository<RoleKeyCapability> _roleKeyCapabilities;
    private readonly IBaseRepository<PositionRole> _positionRoles;
    private readonly IBaseRepository<EmployeeRoleAssignment> _roleAssignments;
    private readonly IBaseRepository<AuditTrailEntry> _auditEntries;
    private readonly IEmployeeUserManagementGateway _gateway;
    private readonly ILogger<RoleGrantGuard> _logger;
    private readonly IReadOnlyList<string> _adminLevelMenuKeys;
    private readonly IReadOnlyList<string> _adminLevelCapabilityKeys;

    public RoleGrantGuard(
        IIdentityContext identityContext,
        IAuditContextAccessor auditContext,
        IBaseRepository<Menu> menus,
        IBaseRepository<RoleKeyPermission> roleKeyPermissions,
        IBaseRepository<RoleKeyCapability> roleKeyCapabilities,
        IBaseRepository<PositionRole> positionRoles,
        IBaseRepository<EmployeeRoleAssignment> roleAssignments,
        IBaseRepository<AuditTrailEntry> auditEntries,
        IEmployeeUserManagementGateway gateway,
        ILogger<RoleGrantGuard> logger)
        : this(
            identityContext,
            auditContext,
            menus,
            roleKeyPermissions,
            roleKeyCapabilities,
            positionRoles,
            roleAssignments,
            auditEntries,
            gateway,
            logger,
            AdminLevelAccess.AdminLevelMenuKeys,
            AdminLevelAccess.AdminLevelCapabilityKeys)
    {
    }

    /// <summary>Unit tests only: lets a test add an admin-level capability key (there are none today).</summary>
    internal RoleGrantGuard(
        IIdentityContext identityContext,
        IAuditContextAccessor auditContext,
        IBaseRepository<Menu> menus,
        IBaseRepository<RoleKeyPermission> roleKeyPermissions,
        IBaseRepository<RoleKeyCapability> roleKeyCapabilities,
        IBaseRepository<PositionRole> positionRoles,
        IBaseRepository<EmployeeRoleAssignment> roleAssignments,
        IBaseRepository<AuditTrailEntry> auditEntries,
        IEmployeeUserManagementGateway gateway,
        ILogger<RoleGrantGuard> logger,
        IReadOnlyList<string> adminLevelMenuKeys,
        IReadOnlyList<string> adminLevelCapabilityKeys)
    {
        _identityContext = identityContext;
        _auditContext = auditContext;
        _menus = menus;
        _roleKeyPermissions = roleKeyPermissions;
        _roleKeyCapabilities = roleKeyCapabilities;
        _positionRoles = positionRoles;
        _roleAssignments = roleAssignments;
        _auditEntries = auditEntries;
        _gateway = gateway;
        _logger = logger;
        _adminLevelMenuKeys = adminLevelMenuKeys;
        _adminLevelCapabilityKeys = adminLevelCapabilityKeys;
    }

    public async Task EnsureAllowedAsync(
        RoleGrantRoute route,
        Employee? employee,
        int? loginUserId,
        IEnumerable<string> rolesNow,
        IEnumerable<string> rolesAfter,
        CancellationToken cancellationToken = default)
    {
        var caller = _identityContext.GetCurrent();
        if (AdminLevelAccess.IsAdmin(caller.RoleKeys))
            return;

        var now = Normalize(rolesNow);
        var after = Normalize(rolesAfter);
        var added = after.Where(k => !now.Contains(k)).ToList();
        var removed = now.Where(k => !after.Contains(k)).ToList();
        if (added.Count == 0 && removed.Count == 0)
            return;

        var changed = added.Concat(removed).ToHashSet(StringComparer.Ordinal);
        IReadOnlySet<string> adminLevel;
        try
        {
            adminLevel = await GetAdminLevelRoleKeysAsync(changed, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail closed: when the admin-level set cannot be worked out, every changed role counts as admin-level.
            _logger.LogError(ex, "Role grant check could not read the admin-level roles; refusing route {Route}.", route);
            adminLevel = changed;
        }

        var adminLevelAdded = added.Where(adminLevel.Contains).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var adminLevelRemoved = removed.Where(adminLevel.Contains).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (adminLevelAdded.Count == 0 && adminLevelRemoved.Count == 0)
            return;

        loginUserId ??= LinkedUserId(employee);
        var isSelf = employee is not null
            && caller.UserId is int callerUserId
            && string.Equals(
                employee.ExternalIdentityKey,
                callerUserId.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal);

        _logger.LogWarning(
            "Role grant refused: route {Route}, employee {EmployeeId}, login {LoginUserId}, actor {ActorUserId}, " +
            "admin-level added {AdminLevelAdded}, removed {AdminLevelRemoved}, self {IsSelf}.",
            route,
            employee?.Id,
            loginUserId,
            caller.UserId,
            string.Join(",", adminLevelAdded),
            string.Join(",", adminLevelRemoved),
            isSelf);

        await WriteRefusalAuditAsync(route, employee, loginUserId, adminLevelAdded, adminLevelRemoved, isSelf, cancellationToken);

        throw new RoleGrantRefusedException(
            adminLevelAdded.Concat(adminLevelRemoved).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList());
    }

    public async Task<IReadOnlyList<string>> GetHeldRoleKeysAsync(Employee employee, CancellationToken cancellationToken = default)
    {
        var linkedUser = await EmployeeLinkedIdentityHelper.TryResolveLinkedUserAsync(employee, _gateway, cancellationToken);
        if (linkedUser is not null)
            return await GetLoginRoleKeysAsync(linkedUser.Id, cancellationToken);

        var assigned = await _roleAssignments.GetQueryable()
            .AsNoTracking()
            .Where(a => a.EmployeeId == employee.Id)
            .Select(a => a.RoleKey)
            .ToListAsync(cancellationToken);
        return Normalize(assigned).ToList();
    }

    public async Task<IReadOnlyList<string>> GetLoginRoleKeysAsync(int userId, CancellationToken cancellationToken = default)
    {
        var roleKeys = await _gateway.GetRoleKeysForUserAsync(userId, cancellationToken);
        return Normalize(roleKeys).ToList();
    }

    public async Task<IReadOnlyList<string>> GetEffectiveRoleKeysAsync(
        int employeeId,
        int? jobPositionId,
        IEnumerable<string>? directRoleKeys = null,
        CancellationToken cancellationToken = default)
    {
        var direct = directRoleKeys?.ToList();
        if (direct is null)
        {
            direct = await _roleAssignments.GetQueryable()
                .AsNoTracking()
                .Where(a => a.EmployeeId == employeeId && a.Source == EmployeeRoleSource.DirectOverride)
                .Select(a => a.RoleKey)
                .ToListAsync(cancellationToken);
        }

        var positionRoleKeys = await GetPositionRoleKeysAsync(jobPositionId, cancellationToken);
        return Normalize(direct.Concat(positionRoleKeys)).ToList();
    }

    public async Task<IReadOnlyList<string>> GetPositionRoleKeysAsync(int? jobPositionId, CancellationToken cancellationToken = default)
    {
        if (jobPositionId is not int positionId)
            return [];

        var roleKeys = await _positionRoles.GetQueryable()
            .AsNoTracking()
            .Where(r => r.JobPositionId == positionId)
            .Select(r => r.RoleKey)
            .ToListAsync(cancellationToken);
        return Normalize(roleKeys).ToList();
    }

    /// <summary>
    /// Which of <paramref name="roleKeys"/> are admin-level: an admin role key, or a role with an Allowed admin-level
    /// menu or capability. Read from EMS's own tables, so it works without User Management role metadata.
    /// </summary>
    private async Task<IReadOnlySet<string>> GetAdminLevelRoleKeysAsync(
        IReadOnlySet<string> roleKeys,
        CancellationToken cancellationToken)
    {
        var result = roleKeys.Where(AdminLevelAccess.IsAdminRoleKey).ToHashSet(StringComparer.Ordinal);

        var menuKeys = _adminLevelMenuKeys.ToList();
        var menuIds = await _menus.GetQueryable()
            .AsNoTracking()
            .Where(m => menuKeys.Contains(m.Key))
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);
        if (menuIds.Count > 0)
        {
            var withMenu = await _roleKeyPermissions.GetQueryable()
                .AsNoTracking()
                .Where(p => p.Allowed && menuIds.Contains(p.MenuId))
                .Select(p => p.RoleKey)
                .ToListAsync(cancellationToken);
            result.UnionWith(Normalize(withMenu).Where(roleKeys.Contains));
        }

        if (_adminLevelCapabilityKeys.Count > 0)
        {
            var capabilityKeys = _adminLevelCapabilityKeys.ToList();
            var withCapability = await _roleKeyCapabilities.GetQueryable()
                .AsNoTracking()
                .Where(c => c.Allowed && capabilityKeys.Contains(c.CapabilityKey))
                .Select(c => c.RoleKey)
                .ToListAsync(cancellationToken);
            result.UnionWith(Normalize(withCapability).Where(roleKeys.Contains));
        }

        return result;
    }

    /// <summary>
    /// One audit row per refusal, saved on its own (the guard runs before the route tracks any change). A failed
    /// write is logged and the request is still refused.
    /// </summary>
    private async Task WriteRefusalAuditAsync(
        RoleGrantRoute route,
        Employee? employee,
        int? loginUserId,
        IReadOnlyList<string> adminLevelAdded,
        IReadOnlyList<string> adminLevelRemoved,
        bool isSelf,
        CancellationToken cancellationToken)
    {
        try
        {
            var actor = _auditContext.GetCurrentUser();
            var entry = new AuditTrailEntry
            {
                EntityName = AuditEntityName,
                EntityKey = employee is null
                    ? NewEmployeeAuditKey
                    : employee.Id.ToString(CultureInfo.InvariantCulture),
                Action = AuditRefusedAction,
                OldValuesJson = null,
                NewValuesJson = JsonSerializer.Serialize(
                    new
                    {
                        route = route.ToString(),
                        employeeId = employee?.Id,
                        loginUserId,
                        adminLevelAdded,
                        adminLevelRemoved,
                        isSelf,
                    },
                    AuditJson),
                ChangedAtUtc = DateTime.UtcNow,
                ActorUserId = actor.UserId,
                ActorEmail = actor.Email,
                ActorUserName = actor.UserName,
                CorrelationId = _auditContext.GetCorrelationId(),
            };

            await _auditEntries.AddAsync(entry, cancellationToken);
            await _auditEntries.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Could not write the refused role grant audit row for route {Route}.", route);
        }
    }

    private static int? LinkedUserId(Employee? employee)
        => int.TryParse(employee?.ExternalIdentityKey, NumberStyles.Integer, CultureInfo.InvariantCulture, out var userId)
            ? userId
            : null;

    private static HashSet<string> Normalize(IEnumerable<string> roleKeys)
        => roleKeys
            .Select(AdminLevelAccess.NormalizeRoleKey)
            .Where(k => k.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
}
