using EMS.Domain.DbModels;

namespace EMS.Application.Services.Authorization;

/// <summary>
/// B28: the only place the rule "only an admin can give or remove an admin-level role" lives. Every route in
/// <see cref="RoleGrantRoute"/> calls <see cref="EnsureAllowedAsync"/> before it tracks, saves or sends any change.
/// <list type="number">
/// <item>An admin (<see cref="AdminLevelAccess.IsAdmin"/>) is always allowed.</item>
/// <item>Otherwise the roles added and removed are worked out (normalised keys). If any of them is admin-level
/// (<see cref="AdminLevelAccess"/>), the change is refused with <see cref="RoleGrantRefusedException"/> and one
/// refused-attempt audit row is written.</item>
/// <item>Admin-level roles the person keeps unchanged do not block the change (B28 N1).</item>
/// </list>
/// If the admin-level lookup fails, every changed role counts as admin-level (fail closed).
/// </summary>
public interface IRoleGrantGuard
{
    /// <summary>
    /// Refuses (throws <see cref="RoleGrantRefusedException"/>) when a non-admin caller would give or remove an
    /// admin-level role. <paramref name="employee"/> is null for a new employee (R4).
    /// <paramref name="loginUserId"/> is the login whose roles change, when there is one.
    /// </summary>
    Task EnsureAllowedAsync(
        RoleGrantRoute route,
        Employee? employee,
        int? loginUserId,
        IEnumerable<string> rolesNow,
        IEnumerable<string> rolesAfter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The same check when the background job applies a scheduled position change (B28 round 2): the actor is the
    /// person who scheduled it (<see cref="EmployeeScheduledChange.CreatedByUserId"/>), an admin when their login holds
    /// an admin role key now. A change with no recorded actor counts as a non-admin's. Throws
    /// <see cref="RoleGrantRefusedException"/> when refused.
    /// </summary>
    Task EnsureScheduledChangeAllowedAsync(
        EmployeeScheduledChange change,
        Employee employee,
        IEnumerable<string> rolesNow,
        IEnumerable<string> rolesAfter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The roles the person holds now: the linked login's User Management roles when the employee has a login,
    /// otherwise the employee's role assignment rows.
    /// </summary>
    Task<IReadOnlyList<string>> GetHeldRoleKeysAsync(Employee employee, CancellationToken cancellationToken = default);

    /// <summary>A login's current User Management role keys (for linking or inviting an existing login).</summary>
    Task<IReadOnlyList<string>> GetLoginRoleKeysAsync(int userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The roles a role sync would give the employee: their direct roles (the stored direct overrides, or
    /// <paramref name="directRoleKeys"/> when given) plus the roles of <paramref name="jobPositionId"/>.
    /// </summary>
    Task<IReadOnlyList<string>> GetEffectiveRoleKeysAsync(
        int employeeId,
        int? jobPositionId,
        IEnumerable<string>? directRoleKeys = null,
        CancellationToken cancellationToken = default);

    /// <summary>The roles a job position grants (none for no position).</summary>
    Task<IReadOnlyList<string>> GetPositionRoleKeysAsync(int? jobPositionId, CancellationToken cancellationToken = default);
}
