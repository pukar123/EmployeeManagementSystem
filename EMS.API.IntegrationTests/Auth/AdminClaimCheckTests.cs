using System.Security.Claims;
using EMS.API.Auth;
using EMS.API.Services;
using Microsoft.AspNetCore.Http;

namespace EMS.API.IntegrationTests.Auth;

/// <summary>
/// B30 AC-2: the admin policies (<see cref="AdminClaimCheck"/>) and the Application services (through
/// <see cref="HttpContextIdentityContext"/>) read the same role keys from the same helper, so a token that carries the
/// admin role in only one of the two role claim types gives the same answer everywhere.
/// </summary>
public sealed class AdminClaimCheckTests
{
    [TestCase(ClaimTypes.Role, "Admin")]
    [TestCase(ClaimTypes.Role, "Administrator")]
    [TestCase(ClaimTypes.Role, "administrator")]
    [TestCase(ClaimTypes.Role, "admin")]
    [TestCase("roles", "ADMIN")]
    [TestCase("roles", "ADMINISTRATOR")]
    public void AnAdminRole_InOneClaimTypeOnly_IsAdmin_ForThePolicyAndTheServices(string claimType, string role)
    {
        var user = SignedIn((claimType, role));

        var snapshot = IdentityOf(user);

        Assert.Multiple(() =>
        {
            Assert.That(AdminClaimCheck.IsAdmin(user), Is.True, "policy");
            Assert.That(EMS.Application.Services.Authorization.AdminLevelAccess.IsAdmin(snapshot.RoleKeys), Is.True, "services");
            Assert.That(snapshot.RoleKeys, Is.EqualTo(new[] { role.Trim().ToUpperInvariant() }));
        });
    }

    [Test]
    public void BothClaimTypes_GiveOneRoleKey()
    {
        var user = SignedIn((ClaimTypes.Role, "Administrator"), ("roles", "ADMINISTRATOR"), (ClaimTypes.Role, " Manager "));

        Assert.Multiple(() =>
        {
            Assert.That(IdentityOf(user).RoleKeys, Is.EqualTo(new[] { "ADMINISTRATOR", "MANAGER" }));
            Assert.That(AdminClaimCheck.IsAdmin(user), Is.True);
        });
    }

    [TestCase("Manager")]
    [TestCase("SuperAdmin")]
    [TestCase("Admins")]
    [TestCase("ADMIN_HR")]
    public void OtherRoles_AreNotAdmin(string role)
    {
        var user = SignedIn((ClaimTypes.Role, role), ("roles", role.ToUpperInvariant()));

        Assert.Multiple(() =>
        {
            Assert.That(AdminClaimCheck.IsAdmin(user), Is.False, "policy");
            Assert.That(EMS.Application.Services.Authorization.AdminLevelAccess.IsAdmin(IdentityOf(user).RoleKeys), Is.False, "services");
        });
    }

    [Test]
    public void AnonymousUser_IsNotAdmin_AndHasNoRoleKeys()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        Assert.Multiple(() =>
        {
            Assert.That(AdminClaimCheck.IsAdmin(anonymous), Is.False);
            Assert.That(IdentityOf(anonymous).RoleKeys, Is.Empty);
        });
    }

    private static ClaimsPrincipal SignedIn(params (string Type, string Value)[] roles)
    {
        var claims = new List<Claim> { new("sub", "4242") };
        claims.AddRange(roles.Select(r => new Claim(r.Type, r.Value)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "Test"));
    }

    private static EMS.Application.Services.Authorization.UserIdentitySnapshot IdentityOf(ClaimsPrincipal user)
        => new HttpContextIdentityContext(new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = user } }).GetCurrent();
}
