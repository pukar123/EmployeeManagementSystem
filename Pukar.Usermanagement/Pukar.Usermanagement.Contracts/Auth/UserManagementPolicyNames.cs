namespace Pukar.Usermanagement.Contracts.Auth;

/// <summary>
/// B30: names of the User Management admin policies. The UM controllers use these with <c>[Authorize(Policy = ...)]</c>
/// instead of <c>[Authorize(Roles = ...)]</c>, and both hosts register them (EMS.API, which runs UM in-process, and the
/// standalone <c>Pukar.Usermanagement.Host</c>). Each means "is an admin" by the one shared rule
/// (<c>Pukar.Shared.Authorization.AdminRoles</c>). The values start with <c>Um</c> so they never clash with EMS's own
/// policy names (EMS already has a <c>RoleAdmin</c> policy for job-position roles).
/// </summary>
public static class UserManagementPolicyNames
{
    /// <summary>Listing, creating and changing users, setting a user's password, and reading or setting a user's roles.</summary>
    public const string UserAdmin = "UmUserAdmin";

    /// <summary>Reading role metadata, and creating, changing and deleting roles.</summary>
    public const string RoleAdmin = "UmRoleAdmin";

    /// <summary>Every User Management admin policy, so a host can register them all from one list.</summary>
    public static readonly IReadOnlyList<string> All = [UserAdmin, RoleAdmin];
}
