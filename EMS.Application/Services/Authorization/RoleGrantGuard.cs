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

    public Task EnsureAllowedAsync(
        RoleGrantRoute route,
        Employee? employee,
        int? loginUserId,
        IEnumerable<string> rolesNow,
        IEnumerable<string> rolesAfter,
        CancellationToken cancellationToken = default)
    {
        var caller = _identityContext.GetCurrent();
        return CheckAsync(
            route,
            employee,
            loginUserId,
            AdminLevelAccess.IsAdmin(caller.RoleKeys),
            caller,
            _auditContext.GetCurrentUser(),
            _auditContext.GetCorrelationId(),
            rolesNow,
            rolesAfter,
            cancellationToken);
    }

    public async Task EnsureScheduledChangeAllowedAsync(
        EmployeeScheduledChange change,
        Employee employee,
        IEnumerable<string> rolesNow,
        IEnumerable<string> rolesAfter,
        CancellationToken cancellationToken = default)
    {
        // No one is signed in when a scheduled change is applied, so the actor is the person who scheduled it.
        // A change with no recorded actor (made before B28) counts as made by a non-admin.
        var actor = new UserIdentitySnapshot
        {
            UserId = change.CreatedByUserId,
            Email = change.CreatedByEmail,
            UserName = change.CreatedByUserName,
        };
        var actorIsAdmin = await IsAdminLoginAsync(change.CreatedByUserId, cancellationToken);

        await CheckAsync(
            RoleGrantRoute.ScheduledPositionChangeApplied,
            employee,
            loginUserId: null,
            actorIsAdmin,
            actor,
            actor,
            correlationId: $"scheduled-change:{change.Id.ToString(CultureInfo.InvariantCulture)}",
            rolesNow,
            rolesAfter,
            cancellationToken);
    }

    private async Task CheckAsync(
        RoleGrantRoute route,
        Employee? employee,
        int? loginUserId,
        bool actorIsAdmin,
        UserIdentitySnapshot actor,
        UserIdentitySnapshot auditActor,
        string? correlationId,
        IEnumerable<string> rolesNow,
        IEnumerable<string> rolesAfter,
        CancellationToken cancellationToken)
    {
        if (actorIsAdmin)
            return;

        var now = Normalize(rolesNow);
        var after = Normalize(rolesAfter);
        var added = after.Where(k => !now.Contains(k)).ToList();
        var removed = now.Where(k => !after.Contains(k)).ToList();
        if (added.Count == 0 && removed.Count == 0)
            return;

        var changed = added.Concat(removed).ToHashSet(StringComparer.Ordinal);
        IReadOnlySet<string> adminLevel;
        var checkFailed = false;
        try
        {
            adminLevel = await GetAdminLevelRoleKeysAsync(changed, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail closed: when the admin-level set cannot be worked out, the change is refused. The audit row lists
            // every changed role and says the check failed; the message says so too (not that the roles are admin-level).
            _logger.LogError(ex, "Role grant check could not read the admin-level roles; refusing route {Route}.", route);
            adminLevel = changed;
            checkFailed = true;
        }

        var adminLevelAdded = added.Where(adminLevel.Contains).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var adminLevelRemoved = removed.Where(adminLevel.Contains).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (adminLevelAdded.Count == 0 && adminLevelRemoved.Count == 0)
            return;

        loginUserId ??= LinkedUserId(employee);
        var isSelf = employee is not null
            && actor.UserId is int actorUserId
            && string.Equals(
                employee.ExternalIdentityKey,
                actorUserId.ToString(CultureInfo.InvariantCulture),
                StringComparison.Ordinal);

        _logger.LogWarning(
            "Role grant refused: route {Route}, employee {EmployeeId}, login {LoginUserId}, actor {ActorUserId}, " +
            "admin-level added {AdminLevelAdded}, removed {AdminLevelRemoved}, self {IsSelf}, check failed {CheckFailed}.",
            route,
            employee?.Id,
            loginUserId,
            actor.UserId,
            string.Join(",", adminLevelAdded),
            string.Join(",", adminLevelRemoved),
            isSelf,
            checkFailed);

        await WriteRefusalAuditAsync(
            new RefusalDetails(route, employee, loginUserId, adminLevelAdded, adminLevelRemoved, isSelf, checkFailed),
            auditActor,
            correlationId,
            cancellationToken);

        // The message never names the roles (they can say what the target holds); the audit row has the detail.
        throw new RoleGrantRefusedException(
            checkFailed ? RoleGrantMessages.CheckFailed : RoleGrantMessages.AdminLevelRoleDenied,
            adminLevelAdded.Concat(adminLevelRemoved).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList());
    }

    private async Task<bool> IsAdminLoginAsync(int? userId, CancellationToken cancellationToken)
    {
        if (userId is not int id)
            return false;

        try
        {
            return AdminLevelAccess.IsAdmin(await _gateway.GetRoleKeysForUserAsync(id, cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Could not read the roles of user {UserId}; treating them as a non-admin.", id);
            return false;
        }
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
        RefusalDetails details,
        UserIdentitySnapshot actor,
        string? correlationId,
        CancellationToken cancellationToken)
    {
        try
        {
            var entry = new AuditTrailEntry
            {
                EntityName = AuditEntityName,
                EntityKey = details.Employee is null
                    ? NewEmployeeAuditKey
                    : details.Employee.Id.ToString(CultureInfo.InvariantCulture),
                Action = AuditRefusedAction,
                OldValuesJson = null,
                NewValuesJson = JsonSerializer.Serialize(
                    new
                    {
                        route = details.Route.ToString(),
                        employeeId = details.Employee?.Id,
                        loginUserId = details.LoginUserId,
                        adminLevelAdded = details.AdminLevelAdded,
                        adminLevelRemoved = details.AdminLevelRemoved,
                        isSelf = details.IsSelf,
                        checkFailed = details.CheckFailed,
                    },
                    AuditJson),
                ChangedAtUtc = DateTime.UtcNow,
                ActorUserId = actor.UserId,
                ActorEmail = actor.Email,
                ActorUserName = actor.UserName,
                CorrelationId = correlationId,
            };

            await _auditEntries.AddAsync(entry, cancellationToken);
            await _auditEntries.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Could not write the refused role grant audit row for route {Route}.", details.Route);
        }
    }

    private sealed record RefusalDetails(
        RoleGrantRoute Route,
        Employee? Employee,
        int? LoginUserId,
        IReadOnlyList<string> AdminLevelAdded,
        IReadOnlyList<string> AdminLevelRemoved,
        bool IsSelf,
        bool CheckFailed);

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
