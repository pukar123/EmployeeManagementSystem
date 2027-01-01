using Pukar.Shared.Authorization;

namespace EMS.Application.Services.Authorization;

/// <summary>
/// B28: the one definition of "admin-level". A role is admin-level when its key is an admin role key, or when it is
/// granted (Allowed) any of the admin-level menus or capabilities below. <see cref="IRoleGrantGuard"/> uses it to decide
/// which role changes only an admin may make.
/// <para>
/// Keep every "menu-as-permission" key here. A future menu or capability that grants real power on its own must be
/// added to <see cref="AdminLevelMenuKeys"/> or <see cref="AdminLevelCapabilityKeys"/>, or a non-admin could hand it out.
/// </para>
/// <para>
/// B30: the admin rule itself (the admin role keys, how a key is normalised, and reading role claims) now lives in
/// <see cref="AdminRoles"/> (Pukar.Shared), so EMS and User Management share it. This class stays the EMS entry point:
/// <see cref="AdminRoleKeys"/>, <see cref="NormalizeRoleKey"/>, <see cref="IsAdminRoleKey"/> and <see cref="IsAdmin"/>
/// forward to it and never keep a copy.
/// </para>
/// </summary>
public static class AdminLevelAccess
{
    /// <summary>Leave admin (B06): every leave request, certificates, leave types and rules, accrual and year reset, adjustments (B19).</summary>
    public const string LeaveAdminMenuKey = "leave.admin";

    /// <summary>Attendance admin (B07): record and read anyone's attendance.</summary>
    public const string AttendanceAdminMenuKey = "attendance.admin";

    /// <summary>Document admin (B09): list, upload, change and delete anyone's documents.</summary>
    public const string DocumentAdminMenuKey = "documents.admin";

    /// <summary>Role keys that are full admins by name, even with no menus (normalised: trimmed, upper case).</summary>
    public static IReadOnlySet<string> AdminRoleKeys => AdminRoles.AdminRoleKeys;

    /// <summary>
    /// Menus that grant power on their own. Their child menus (for example <c>leave.admin.settings</c>) only show
    /// sidebar links and are not admin-level (B28 N4).
    /// </summary>
    public static readonly IReadOnlyList<string> AdminLevelMenuKeys =
    [
        LeaveAdminMenuKey,
        AttendanceAdminMenuKey,
        DocumentAdminMenuKey,
    ];

    /// <summary>
    /// Capabilities that grant power on their own. None today: the <c>employees.*</c> capabilities are ordinary HR
    /// capabilities (B28 N3). Add a key here to make it admin-level.
    /// </summary>
    public static readonly IReadOnlyList<string> AdminLevelCapabilityKeys = [];

    /// <summary>Trims and upper-cases a role key; blank becomes an empty string.</summary>
    public static string NormalizeRoleKey(string? roleKey)
        => AdminRoles.NormalizeRoleKey(roleKey);

    /// <summary>True when the role key is ADMIN or ADMINISTRATOR, in any case and with any spaces around it.</summary>
    public static bool IsAdminRoleKey(string? roleKey)
        => AdminRoles.IsAdminRoleKey(roleKey);

    /// <summary>
    /// True when the caller is an admin: one of their role keys is an admin role key. A leave, attendance or
    /// document admin is not an admin for this purpose.
    /// </summary>
    public static bool IsAdmin(IEnumerable<string> roleKeys)
        => AdminRoles.IsAdmin(roleKeys);
}
