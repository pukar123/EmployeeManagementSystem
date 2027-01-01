using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Pukar.Shared.Authorization;
using Pukar.Usermanagement.Contracts.Auth;

namespace Pukar.Usermanagement.API.Authorization;

/// <summary>
/// B30: registers the User Management admin policies (<see cref="UserManagementPolicyNames"/>). Both hosts call
/// <see cref="AddUserManagementAdminPolicies"/>: EMS.API (UM in-process) and the standalone UM host.
/// </summary>
public static class UserManagementAdminPolicies
{
    public static AuthorizationOptions AddUserManagementAdminPolicies(this AuthorizationOptions options)
    {
        foreach (var policyName in UserManagementPolicyNames.All)
            options.AddPolicy(policyName, RequireAdmin);

        return options;
    }

    /// <summary>
    /// An authenticated user on the user JWT scheme whose role claims hold an admin role key (the shared rule). A
    /// service token carries scopes, not roles, so it never passes.
    /// </summary>
    public static void RequireAdmin(AuthorizationPolicyBuilder policy)
    {
        policy.AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme);
        policy.RequireAuthenticatedUser();
        policy.RequireAssertion(context => AdminRoles.IsAdmin(context.User));
    }
}
