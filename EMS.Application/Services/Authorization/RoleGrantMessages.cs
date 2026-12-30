namespace EMS.Application.Services.Authorization;

/// <summary>
/// B28: the refusal messages for a role change only an admin may make. They never name roles: the roles can say what
/// the target person holds. The audit row keeps the detail.
/// </summary>
public static class RoleGrantMessages
{
    public const string AdminLevelRoleDenied = "Only an administrator can give or remove an admin-level role.";

    /// <summary>The guard could not work out which roles are admin-level, so it refused (fail closed).</summary>
    public const string CheckFailed =
        "The role change could not be checked, so it was not made. Try again, or ask an administrator.";
}
