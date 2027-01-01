using System.Security.Claims;
using Pukar.Shared.Authorization;

namespace EMS.API.Auth;

/// <summary>
/// The one test for "this signed-in user is an admin", shared by the admin policies so they cannot drift apart
/// (all except <see cref="AuthorizationPolicyNames.LeaveAdmin"/>, <see cref="AuthorizationPolicyNames.AttendanceAdmin"/> and
/// <see cref="AuthorizationPolicyNames.DocumentAdmin"/>, which use the Application leave, attendance and document admin
/// checks since B06, B07 and B09).
/// B30: the user's role keys come from both role claim types (<see cref="AdminRoles.RoleKeysFrom"/>), and the user is an
/// admin when one of them is ADMIN or ADMINISTRATOR, in any case (<see cref="AdminRoles"/>, the rule EMS and User
/// Management share).
/// </summary>
public static class AdminClaimCheck
{
    public static bool IsAdmin(ClaimsPrincipal user)
        => AdminRoles.IsAdmin(user);
}
