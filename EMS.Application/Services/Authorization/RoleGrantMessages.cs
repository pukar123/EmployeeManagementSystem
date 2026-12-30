using System.Globalization;

namespace EMS.Application.Services.Authorization;

/// <summary>B28: the refusal message for a role change only an admin may make.</summary>
public static class RoleGrantMessages
{
    /// <summary>Format with the admin-level role keys that caused the refusal, comma separated.</summary>
    public const string AdminLevelRoleDenied = "Only an administrator can give or remove an admin-level role ({0}).";

    public static string ForRoleKeys(IEnumerable<string> roleKeys)
        => string.Format(CultureInfo.InvariantCulture, AdminLevelRoleDenied, string.Join(", ", roleKeys));
}
