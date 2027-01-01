using System.Globalization;
using System.Security.Claims;
using Pukar.Shared.Authorization;
using Pukar.Usermanagement.Contracts.Auth;

namespace Pukar.Usermanagement.UnitTests.AdminRule;

/// <summary>B30 AC-1 and AC-2: the one shared admin rule (<see cref="AdminRoles"/>) and its claims helper.</summary>
public sealed class AdminRolesTests
{
    [TestCase("ADMIN")]
    [TestCase("admin")]
    [TestCase(" Admin ")]
    [TestCase("ADMINISTRATOR")]
    [TestCase("Administrator")]
    [TestCase("administrator")]
    [TestCase("\tadministrator\n")]
    public void IsAdminRoleKey_AdminNames_InAnyCaseAndWithSpaces_AreAdmin(string roleKey)
    {
        Assert.Multiple(() =>
        {
            Assert.That(AdminRoles.IsAdminRoleKey(roleKey), Is.True);
            Assert.That(AdminRoles.IsAdmin(new[] { "EMPLOYEE", roleKey }), Is.True);
        });
    }

    [TestCase("Admins")]
    [TestCase("SuperAdmin")]
    [TestCase("ADMIN_HR")]
    [TestCase("Sys Admin")]
    [TestCase("administrators")]
    [TestCase("ADMINISTRATOR ADMIN")]
    [TestCase("")]
    [TestCase("   ")]
    public void IsAdminRoleKey_OtherNames_AreNotAdmin(string? roleKey)
    {
        Assert.Multiple(() =>
        {
            Assert.That(AdminRoles.IsAdminRoleKey(roleKey), Is.False);
            Assert.That(AdminRoles.IsAdmin(new[] { roleKey }), Is.False);
        });
    }

    [Test]
    public void IsAdmin_NoRoles_IsNotAdmin()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AdminRoles.IsAdminRoleKey(null), Is.False);
            Assert.That(AdminRoles.IsAdmin(new string?[] { null, " " }), Is.False);
            Assert.That(AdminRoles.IsAdmin(Array.Empty<string>()), Is.False);
            Assert.That(AdminRoles.IsAdmin((IEnumerable<string?>?)null), Is.False);
            Assert.That(AdminRoles.IsAdmin((ClaimsPrincipal?)null), Is.False);
            Assert.That(AdminRoles.IsAdmin(new ClaimsPrincipal(new ClaimsIdentity())), Is.False);
        });
    }

    [Test]
    public void NormalizeRoleKey_UsesTheInvariantCulture_EvenUnderTurkish()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            // In Turkish, "i".ToUpper() is a dotted capital I, so a current-culture upper case would turn
            // "administrator" into something that is not ADMINISTRATOR.
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            Assert.Multiple(() =>
            {
                Assert.That(AdminRoles.NormalizeRoleKey(" administrator "), Is.EqualTo("ADMINISTRATOR"));
                Assert.That(AdminRoles.IsAdminRoleKey("administrator"), Is.True);
                Assert.That(AdminRoles.IsAdminRoleKey("admin"), Is.True);
            });
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Test]
    public void TheSet_IsExactlyAdminAndAdministrator()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AdminRoles.AdminRoleKeys, Is.EquivalentTo(new[] { "ADMIN", "ADMINISTRATOR" }));
            Assert.That(AdminRoles.SystemAdminRoleKey, Is.EqualTo("ADMIN"));
            Assert.That(AdminRoles.RolesClaimType, Is.EqualTo(AuthContractConstants.RolesClaimType));
        });
    }

    [TestCase(ClaimTypes.Role)]
    [TestCase("roles")]
    public void RoleKeysFrom_AdminInOneClaimTypeOnly_IsAdmin(string claimType)
    {
        var user = Principal((claimType, "Administrator"));

        Assert.Multiple(() =>
        {
            Assert.That(AdminRoles.RoleKeysFrom(user), Is.EqualTo(new[] { "ADMINISTRATOR" }));
            Assert.That(AdminRoles.IsAdmin(user), Is.True);
        });
    }

    [Test]
    public void RoleKeysFrom_BothClaimTypes_TrimsUpperCasesAndRemovesDuplicates()
    {
        var user = Principal(
            (ClaimTypes.Role, " Admin "),
            ("roles", "ADMIN"),
            (ClaimTypes.Role, "Manager"),
            ("roles", "manager"),
            (ClaimTypes.Role, "  "),
            (ClaimTypes.Name, "Admin"));

        Assert.Multiple(() =>
        {
            Assert.That(AdminRoles.RoleKeysFrom(user), Is.EqualTo(new[] { "ADMIN", "MANAGER" }));
            Assert.That(AdminRoles.IsAdmin(user), Is.True);
        });
    }

    [Test]
    public void RoleKeysFrom_NonAdminRoles_AndOtherClaimTypes_AreNotAdmin()
    {
        // A name claim that says "Admin" is not a role.
        var user = Principal((ClaimTypes.Role, "Manager"), ("roles", "HRACCESS"), (ClaimTypes.Name, "Admin"), ("role", "Admin"));

        Assert.That(AdminRoles.IsAdmin(user), Is.False);
    }

    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims)
        => new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), authenticationType: "Test"));
}
