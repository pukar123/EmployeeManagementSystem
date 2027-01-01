using System.Security.Claims;

namespace Pukar.Shared.Authorization;

/// <summary>
/// B30: the one rule for "is this caller an admin", shared by EMS and User Management.
/// <para>
/// A caller is an admin when at least one of their role keys, trimmed and upper-cased with the invariant culture, is
/// <see cref="SystemAdminRoleKey"/> (ADMIN) or <see cref="AdministratorRoleKey"/> (ADMINISTRATOR). A blank key never
/// matches, and there is no substring or prefix matching (<c>SuperAdmin</c> and <c>Admins</c> are not admins).
/// Leave, attendance and document admins (menu holders) are not admins under this rule.
/// </para>
/// <para>
/// It is also the only place that reads role claims from a signed-in user (<see cref="RoleKeysFrom"/>): a role key is
/// the value of a <see cref="ClaimTypes.Role"/> claim or a <c>roles</c> claim, so a token that carries only one of the
/// two claim types gives the same answer. EMS reaches the rule through <c>AdminLevelAccess</c> (EMS.Application),
/// <c>AdminClaimCheck</c> and <c>HttpContextIdentityContext</c> (EMS.API); User Management through its admin policies
/// and <c>InvitationService</c>.
/// </para>
/// </summary>
public static class AdminRoles
{
    /// <summary>The seeded system admin role key. Also the key whose menus and capabilities cannot be emptied.</summary>
    public const string SystemAdminRoleKey = "ADMIN";

    /// <summary>The second admin role key: a role named Administrator (in any case) is a full admin too.</summary>
    public const string AdministratorRoleKey = "ADMINISTRATOR";

    /// <summary>
    /// The secondary role claim the User Management token service writes next to <see cref="ClaimTypes.Role"/>
    /// (the same value as <c>AuthContractConstants.RolesClaimType</c>).
    /// </summary>
    public const string RolesClaimType = "roles";

    /// <summary>Role keys that are full admins by name, even with no menus (normalised: trimmed, upper case).</summary>
    public static readonly IReadOnlySet<string> AdminRoleKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        SystemAdminRoleKey,
        AdministratorRoleKey,
    };

    /// <summary>Trims and upper-cases a role key with the invariant culture; blank becomes an empty string.</summary>
    public static string NormalizeRoleKey(string? roleKey)
        => string.IsNullOrWhiteSpace(roleKey) ? string.Empty : roleKey.Trim().ToUpperInvariant();

    /// <summary>True when the role key is ADMIN or ADMINISTRATOR, in any case and with any spaces around it.</summary>
    public static bool IsAdminRoleKey(string? roleKey)
        => AdminRoleKeys.Contains(NormalizeRoleKey(roleKey));

    /// <summary>True when one of the role keys is an admin role key.</summary>
    public static bool IsAdmin(IEnumerable<string?>? roleKeys)
        => roleKeys is not null && roleKeys.Any(IsAdminRoleKey);

    /// <summary>True when the signed-in user's role claims hold an admin role key.</summary>
    public static bool IsAdmin(ClaimsPrincipal? user)
        => IsAdmin(RoleKeysFrom(user));

    /// <summary>
    /// The user's role keys: the values of every <see cref="ClaimTypes.Role"/> and <c>roles</c> claim, trimmed,
    /// upper-cased and without duplicates. Blank values are left out. An anonymous or missing user has none.
    /// </summary>
    public static IReadOnlyList<string> RoleKeysFrom(ClaimsPrincipal? user)
    {
        if (user is null)
            return [];

        return user.Claims
            .Where(static c => c.Type == ClaimTypes.Role || c.Type == RolesClaimType)
            .Select(static c => NormalizeRoleKey(c.Value))
            .Where(static key => key.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }
}
