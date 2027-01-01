using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using EMS.API.Bootstrap;
using Microsoft.IdentityModel.Tokens;
using Pukar.Usermanagement.API.Authorization;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Contracts.ServiceAuth;

namespace EMS.API.Auth;

/// <summary>
/// Single-host authentication for the consolidated EMS.API deployment.
/// User Management now runs in-process, so EMS validates the JWTs it issues locally
/// with the same symmetric key (<c>Jwt:SigningKey</c>) as <c>IJwtTokenService</c> — there is no
/// remote JWKS fetch and no RSA key. This is the only <c>AddAuthentication</c> registration and it
/// owns the default schemes.
/// </summary>
public static class UserManagementJwtExtensions
{
    /// <summary>
    /// The EMS policies that mean "is an admin" (<see cref="AdminClaimCheck"/>, the one shared rule). B30 adds the
    /// shift, task and onboarding template policies that replace <c>[Authorize(Roles = Admin)]</c>. The User Management
    /// admin policies are registered by <c>AddUserManagementAdminPolicies</c>, the same call the standalone UM host makes.
    /// </summary>
    internal static readonly IReadOnlyList<string> AdminPolicyNames =
    [
        AuthorizationPolicyNames.AdminAccess,
        AuthorizationPolicyNames.RoleAdmin,
        AuthorizationPolicyNames.OrganizationAdmin,
        AuthorizationPolicyNames.MenuAdmin,
        AuthorizationPolicyNames.ShiftAdmin,
        AuthorizationPolicyNames.TaskAdmin,
        AuthorizationPolicyNames.OnboardingAdmin,
    ];

    public static IServiceCollection AddUserManagementJwtAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var jwt = configuration.GetSection(JwtTokenOptions.SectionName);
        var issuer = jwt["Issuer"];
        var audience = jwt["Audience"];

        if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(audience))
            throw new InvalidOperationException(
                "Jwt:Issuer and Jwt:Audience are required for the consolidated host to validate User Management tokens.");

        var signingKey = ResolveSigningKey(configuration);

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = issuer,
                    ValidateAudience = true,
                    ValidAudience = audience,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = signingKey,
                    ClockSkew = TimeSpan.FromMinutes(1),
                    RoleClaimType = ClaimTypes.Role,
                    NameClaimType = ClaimTypes.NameIdentifier,
                };
            })
            // Service-token scheme retained as a temporary compatibility surface for the
            // internal UM endpoints. EMS itself no longer acquires or presents service tokens.
            .AddJwtBearer(ServiceAuthConstants.ServiceTokenScheme, options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = issuer,
                    ValidateAudience = true,
                    ValidAudience = ServiceAuthConstants.ServiceAudience,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = signingKey,
                    ClockSkew = TimeSpan.FromMinutes(1),
                };
            });

        services.AddAuthorization(auth =>
        {
            // These admin policies use the same admin test. The separate names are seams for finer roles later.
            // LeaveAdmin, AttendanceAdmin and DocumentAdmin are not in this list: since B06, B07 and B09 they mean
            // "admin or leave.admin menu", "admin or attendance.admin menu" and "admin or documents.admin menu" (see below).
            // B30: an authenticated user on the user JWT scheme (a service token has scopes, not roles, and never passes).
            foreach (var policyName in AdminPolicyNames)
            {
                auth.AddPolicy(policyName, policy => policy
                    .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                    .RequireAuthenticatedUser()
                    .RequireAssertion(context => AdminClaimCheck.IsAdmin(context.User)));
            }

            // B30: the User Management users and roles screens (UmUserAdmin, UmRoleAdmin), same rule.
            auth.AddUserManagementAdminPolicies();

            // LeaveAdmin follows the Application layer's single leave admin check (ILeaveAdminAccessService).
            auth.AddPolicy(AuthorizationPolicyNames.LeaveAdmin, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new LeaveAdminRequirement()));

            // AttendanceAdmin follows the Application layer's single attendance admin check (IAttendanceAdminAccessService).
            auth.AddPolicy(AuthorizationPolicyNames.AttendanceAdmin, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new AttendanceAdminRequirement()));

            // DocumentAdmin follows the Application layer's single document admin check (IDocumentAdminAccessService).
            auth.AddPolicy(AuthorizationPolicyNames.DocumentAdmin, policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new DocumentAdminRequirement()));

            auth.AddPolicy(ServiceScopes.UsersRead, p => RequireScope(p, ServiceScopes.UsersRead));
            auth.AddPolicy(ServiceScopes.UsersManage, p => RequireScope(p, ServiceScopes.UsersManage));
            auth.AddPolicy(ServiceScopes.RolesRead, p => RequireScope(p, ServiceScopes.RolesRead));
            auth.AddPolicy(ServiceScopes.RolesManage, p => RequireScope(p, ServiceScopes.RolesManage));
            auth.AddPolicy(ServiceScopes.InvitationsManage, p => RequireScope(p, ServiceScopes.InvitationsManage));
        });

        // Scoped: the handler uses the request's identity and the EMS database through the Application check.
        services.AddScoped<IAuthorizationHandler, LeaveAdminAuthorizationHandler>();
        services.AddScoped<IAuthorizationHandler, AttendanceAdminAuthorizationHandler>();
        services.AddScoped<IAuthorizationHandler, DocumentAdminAuthorizationHandler>();

        return services;
    }

    private static void RequireScope(AuthorizationPolicyBuilder policy, string scope)
    {
        policy.AddAuthenticationSchemes(ServiceAuthConstants.ServiceTokenScheme);
        policy.RequireAuthenticatedUser();
        policy.RequireClaim(ServiceAuthConstants.ScopeClaimType, scope);
    }

    private static SecurityKey ResolveSigningKey(IConfiguration configuration)
    {
        // B14: tokens are issued with the symmetric key (AddPukarUserManagement with useRsaSigning: false), so they are
        // validated with the same key. An RSA key (Jwt:SigningKeyPem / SigningKeyPemFile) is refused at start-up by
        // StartupSettingsCheck (R4), which also refuses a missing, short or example key (R1 to R3). This check stays as
        // a guard for any host that skips StartupSettingsCheck.
        var signingKey = configuration[$"{JwtTokenOptions.SectionName}:SigningKey"];
        var problem = StartupSettingsCheck.CheckSigningKey(signingKey);
        if (problem is not null)
            throw new StartupSettingsException(problem);

        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey!));
    }
}
