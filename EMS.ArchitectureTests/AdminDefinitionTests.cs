using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using EMS.API.Auth;
using EMS.Application.Services.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pukar.Shared.Authorization;

namespace EMS.ArchitectureTests;

/// <summary>
/// B30 AT-1 to AT-8: there is one definition of "admin" (<see cref="AdminRoles"/> in Pukar.Shared, reached from EMS
/// through <see cref="AdminLevelAccess"/> and <see cref="AdminClaimCheck"/>). These tests fail when a new check goes
/// around it: a role attribute, <c>IsInRole</c>, an admin role literal, a <c>WellKnownRoles</c> admin constant used for
/// authorisation, role claims read somewhere else, a policy name that is a literal or is not registered, a private admin
/// list, or a menu-as-permission key nobody has classified.
/// <para>
/// The source scans cover the non-test code of EMS.API, EMS.Application, EMS.Infrastructure, EMS.Domain, the User
/// Management projects and Pukar.Shared. They skip <c>obj/</c>, <c>bin/</c>, test projects, whole-line comments and
/// XML doc lines. Each scanner also has a "planted offender" check, so a scanner that silently matches nothing fails.
/// </para>
/// </summary>
public sealed class AdminDefinitionTests
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    private static readonly string[] ScannedProjects =
    [
        "EMS.API",
        "EMS.Application",
        "EMS.Infrastructure",
        "EMS.Domain",
        "Pukar.Usermanagement/Pukar.Usermanagement.API",
        "Pukar.Usermanagement/Pukar.Usermanagement.Application",
        "Pukar.Usermanagement/Pukar.Usermanagement.Infrastructure",
        "Pukar.Usermanagement/Pukar.Usermanagement.Domain",
        "Pukar.Usermanagement/Pukar.Usermanagement.Contracts",
        "Pukar.Usermanagement/Pukar.Usermanagement.Host",
        "Pukar.Usermanagement/Pukar.Shared",
    ];

    private const string RuleFile = "Pukar.Usermanagement/Pukar.Shared/Authorization/AdminRoles.cs";
    private const string WellKnownRolesFile = "Pukar.Usermanagement/Pukar.Usermanagement.Contracts/Roles/WellKnownRoles.cs";
    private const string EmsUmSeedFile = "EMS.API/Bootstrap/UserManagementSeedHostedService.cs";
    private const string UmHostSeedFile = "Pukar.Usermanagement/Pukar.Usermanagement.Host/Bootstrap/AdminUserSeedHostedService.cs";
    private const string EmsRbacSeedFile = "EMS.API/Bootstrap/EmsRbacSeedHostedService.cs";

    /// <summary>AT-3: seed lines that may keep an admin literal (a display name and the seeded ADMIN row key).</summary>
    private static readonly (string File, string Line)[] AllowedAdminLiteralLines =
    [
        (EmsUmSeedFile, "UserName = \"Administrator\","),
        (UmHostSeedFile, "UserName = \"Administrator\","),
        (EmsRbacSeedFile, "private const string AdminRoleKey = \"ADMIN\";"),
    ];

    /// <summary>AT-5: files that may name the role claim types (the helper, the token writer, the claim contract).</summary>
    private static readonly string[] RoleClaimFiles =
    [
        RuleFile,
        "Pukar.Usermanagement/Pukar.Usermanagement.Infrastructure/Services/JwtTokenService.cs",
        "Pukar.Usermanagement/Pukar.Usermanagement.Contracts/Auth/AuthContractConstants.cs",
    ];

    /// <summary>AT-8: menu keys checked with IsMenuAllowedAsync that grant only ordinary access (not admin-level).</summary>
    private static readonly string[] OrdinaryMenuPermissionKeys = ["manager.team"];

    private static readonly Regex AdminLiteral = new(
        "\"\\s*admin(istrator)?s?\\s*\"",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex WellKnownAdminConstant = new(
        @"WellKnownRoles\.Admin(NormalizedName)?\b",
        RegexOptions.CultureInvariant);

    private static readonly Regex RoleClaimRead = new(
        "ClaimTypes\\.Role\\b|\"roles\"|RolesClaimType\\b",
        RegexOptions.CultureInvariant);

    private static readonly Regex PolicyLiteral = new(
        "Policy\\s*=\\s*[$@]*\"",
        RegexOptions.CultureInvariant);

    private static readonly Regex MenuKeyConstant = new(
        "const\\s+string\\s+\\w*MenuKey\\s*=\\s*(?:\"(?<literal>[^\"]+)\"|AdminLevelAccess\\.(?<member>\\w+))\\s*;",
        RegexOptions.CultureInvariant);

    private static readonly Regex MenuKeyComparison = new(
        "\\.Key\\s*==\\s*\"(?<literal>[^\"]+)\"",
        RegexOptions.CultureInvariant);

    private sealed record SourceLine(string File, int Number, string Text)
    {
        public string Location => $"{File}:{Number}";
    }

    // ---------------------------------------------------------------- AT-1 no role attributes

    [Test]
    public void AT1_NoControllerOrAction_UsesAuthorizeRoles()
    {
        var controllers = ControllerTypes(typeof(AdminClaimCheck).Assembly)
            .Concat(ControllerTypes(typeof(Pukar.Usermanagement.API.Controllers.UsersController).Assembly))
            .ToList();

        Assert.That(controllers, Has.Count.GreaterThan(10), "The controller scan found too few controllers.");
        Assert.That(
            RoleAttributeOffenders(controllers),
            Is.Empty,
            "Use [Authorize(Policy = ...)] with a named admin policy, never [Authorize(Roles = ...)] (B30).");
    }

    [Test]
    public void AT1_Scanner_CatchesPlantedRoleAttributes()
        => Assert.That(
            RoleAttributeOffenders([typeof(PlantedClassRolesController), typeof(PlantedActionRolesController)]),
            Is.EquivalentTo(new[]
            {
                $"{nameof(PlantedClassRolesController)}: Roles = Admin",
                $"{nameof(PlantedActionRolesController)}.{nameof(PlantedActionRolesController.Delete)}: Roles = ADMIN",
            }));

    // ---------------------------------------------------------------- AT-2 no IsInRole

    [Test]
    public void AT2_NoSourceLine_CallsIsInRole()
        => Assert.That(
            IsInRoleOffenders(SourceLines()),
            Is.Empty,
            "Use AdminClaimCheck.IsAdmin(User) or AdminLevelAccess.IsAdmin(roleKeys), never IsInRole (B30).");

    [Test]
    public void AT2_Scanner_CatchesPlantedIsInRole()
        => Assert.That(
            IsInRoleOffenders(Planted("if (User.IsInRole(roleName)) return Ok();", "// User.IsInRole(\"Admin\") in a comment")),
            Is.EqualTo(new[] { "Planted.cs:1" }));

    // ---------------------------------------------------------------- AT-3 no admin role literals

    [Test]
    public void AT3_NoAdminRoleLiteral_OutsideTheRule()
        => Assert.That(
            AdminLiteralOffenders(SourceLines()),
            Is.Empty,
            "Use AdminRoles / AdminLevelAccess (or WellKnownRoles for seeding) instead of an admin role literal (B30).");

    [Test]
    public void AT3_Scanner_CatchesPlantedAdminLiterals_AndIgnoresMessages()
        => Assert.That(
            AdminLiteralOffenders(Planted(
                "if (role == \"Admin\") return;",
                "var key = \" administrators \";",
                "var x = $\"ADMINISTRATOR\";",
                "var y = @\"admin\";",
                "throw new Exception(\"Ask your administrator.\");",
                "var z = \"SuperAdmin\";",
                "var w = \"ADMIN_HR\";")),
            Is.EqualTo(new[] { "Planted.cs:1", "Planted.cs:2", "Planted.cs:3", "Planted.cs:4" }));

    // ---------------------------------------------------------------- AT-4 no admin constants for authorisation

    [Test]
    public void AT4_WellKnownAdminConstants_AreOnlyUsedForSeeding()
        => Assert.That(
            WellKnownAdminConstantOffenders(SourceLines()),
            Is.Empty,
            "WellKnownRoles.Admin and AdminNormalizedName are for seeding only; use the shared admin rule to authorise (B30).");

    [Test]
    public void AT4_Scanner_CatchesPlantedWellKnownAdminConstants()
        => Assert.That(
            WellKnownAdminConstantOffenders(Planted(
                "[Authorize(Roles = WellKnownRoles.Admin)]",
                "return name == WellKnownRoles.AdminNormalizedName;",
                "var other = WellKnownRoles.Administrators;")),
            Is.EqualTo(new[] { "Planted.cs:1", "Planted.cs:2" }));

    // ---------------------------------------------------------------- AT-5 one place reads role claims

    [Test]
    public void AT5_RoleClaims_AreOnlyReadByTheClaimsHelper()
        => Assert.That(
            RoleClaimOffenders(SourceLines()),
            Is.Empty,
            "Read role claims only through AdminRoles.RoleKeysFrom (B30).");

    [Test]
    public void AT5_Scanner_CatchesPlantedRoleClaimReads()
        => Assert.That(
            RoleClaimOffenders(Planted(
                "var roles = user.FindAll(ClaimTypes.Role);",
                "var more = user.FindAll(\"roles\");",
                "var again = user.FindAll(AuthContractConstants.RolesClaimType);",
                "RoleClaimType = ClaimTypes.Role,",
                "var name = user.FindFirstValue(ClaimTypes.Name);")),
            Is.EqualTo(new[] { "Planted.cs:1", "Planted.cs:2", "Planted.cs:3" }));

    // ---------------------------------------------------------------- AT-6 policy names are constants and registered

    [Test]
    public void AT6_NoPolicyIsNamedWithAStringLiteral()
        => Assert.That(
            PolicyLiteralOffenders(SourceLines()),
            Is.Empty,
            "Name policies with AuthorizationPolicyNames, UserManagementPolicyNames or ServiceScopes constants (B30).");

    [Test]
    public void AT6_Scanner_CatchesPlantedPolicyLiteral()
        => Assert.That(
            PolicyLiteralOffenders(Planted(
                "[Authorize(Policy = \"AdminAccess\")]",
                "[Authorize(Policy = AuthorizationPolicyNames.AdminAccess)]")),
            Is.EqualTo(new[] { "Planted.cs:1" }));

    [Test]
    public async Task AT6_EveryPolicyUsedByAController_IsRegisteredInEmsApi()
    {
        var used = ControllerTypes(typeof(AdminClaimCheck).Assembly)
            .Concat(ControllerTypes(typeof(Pukar.Usermanagement.API.Controllers.UsersController).Assembly))
            .SelectMany(AuthorizeAttributes)
            .Select(x => x.Attribute.Policy)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

        await using var provider = BuildEmsAuthorization();
        var policies = provider.GetRequiredService<IAuthorizationPolicyProvider>();

        Assert.That(used, Does.Contain(AuthorizationPolicyNames.ShiftAdmin).And.Contain(Pukar.Usermanagement.Contracts.Auth.UserManagementPolicyNames.UserAdmin));
        Assert.That(
            await UnregisteredPolicies(used, policies),
            Is.Empty,
            "A controller names a policy that EMS.API does not register (spelling mistake, or a missing registration).");
    }

    [Test]
    public async Task AT6_Check_CatchesAMisspeltPolicy()
    {
        await using var provider = BuildEmsAuthorization();
        var policies = provider.GetRequiredService<IAuthorizationPolicyProvider>();

        Assert.That(
            await UnregisteredPolicies(["AdminAcess", AuthorizationPolicyNames.AdminAccess], policies),
            Is.EqualTo(new[] { "AdminAcess" }));
    }

    // ---------------------------------------------------------------- AT-7 no private admin lists

    [Test]
    public void AT7_NoSourceFile_DeclaresItsOwnAdminList()
        => Assert.That(
            PrivateAdminListOffenders(SourceLines()),
            Is.Empty,
            "Do not keep a private ADMIN/ADMINISTRATOR list; use AdminLevelAccess.IsAdmin or AdminRoles (B30).");

    [Test]
    public void AT7_Scanner_CatchesAPlantedAdminList()
        => Assert.That(
            PrivateAdminListOffenders(Planted(
                "private static readonly HashSet<string> AdminRoleKeys = new(StringComparer.Ordinal)",
                "{",
                "    \"ADMIN\",",
                "    \"ADMINISTRATOR\",",
                "};")),
            Is.EqualTo(new[] { "Planted.cs:4" }));

    // ---------------------------------------------------------------- AT-8 menu-as-permission keys are classified

    [Test]
    public void AT8_EveryMenuCheckedAsAPermission_IsAdminLevelOrListedAsOrdinary()
    {
        var files = SourceLines()
            .Where(l => l.File.StartsWith("EMS.Application/", StringComparison.Ordinal))
            .GroupBy(l => l.File)
            .ToList();

        Assert.That(
            files.Count(f => f.Any(l => l.Text.Contains("IsMenuAllowedAsync(", StringComparison.Ordinal))),
            Is.GreaterThanOrEqualTo(4),
            "The scan found too few IsMenuAllowedAsync callers.");
        Assert.That(
            files.SelectMany(f => UnclassifiedMenuKeys(f.Key, f.ToList())).ToList(),
            Is.Empty,
            "Add the menu key to AdminLevelAccess.AdminLevelMenuKeys (it grants power on its own) or to " +
            "OrdinaryMenuPermissionKeys in this test (it does not), B28 review item 9.");
    }

    [Test]
    public void AT8_Check_CatchesAnUnclassifiedMenuKey()
    {
        var planted = Planted(
            "private const string PayrollMenuKey = \"payroll.admin\";",
            "return await _permissionEvaluator.IsMenuAllowedAsync(roleKeys, menuId, cancellationToken);").ToList();
        var classified = Planted(
            "private const string LeaveAdminMenuKey = AdminLevelAccess.LeaveAdminMenuKey;",
            "var id = menus.Where(m => m.Key == \"manager.team\");",
            "return await _permissionEvaluator.IsMenuAllowedAsync(roleKeys, menuId, cancellationToken);").ToList();
        var unknown = Planted("return await _permissionEvaluator.IsMenuAllowedAsync(roleKeys, menuId, cancellationToken);").ToList();

        Assert.Multiple(() =>
        {
            Assert.That(UnclassifiedMenuKeys("Planted.cs", planted), Is.EqualTo(new[] { "Planted.cs: payroll.admin" }));
            Assert.That(UnclassifiedMenuKeys("Planted.cs", classified), Is.Empty);
            Assert.That(UnclassifiedMenuKeys("Planted.cs", unknown), Is.EqualTo(new[] { "Planted.cs: no menu key found" }));
        });
    }

    // ---------------------------------------------------------------- the rule itself lives in one place

    [Test]
    public void TheRuleFile_Exists_AndAdminLevelAccessForwardsToIt()
    {
        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(Path.Combine(RepoRoot, RuleFile)), Is.True);
            Assert.That(AdminLevelAccess.AdminRoleKeys, Is.SameAs(AdminRoles.AdminRoleKeys));
            Assert.That(AdminRoles.AdminRoleKeys, Is.EquivalentTo(new[] { AdminRoles.SystemAdminRoleKey, AdminRoles.AdministratorRoleKey }));
            Assert.That(
                File.ReadAllText(Path.Combine(RepoRoot, "EMS.Application", "Services", "Authorization", "AdminLevelAccess.cs")),
                Does.Not.Contain("ToUpperInvariant"),
                "AdminLevelAccess forwards to AdminRoles; it must not normalise role keys itself.");
        });
    }

    // ---------------------------------------------------------------- scanners

    private static IEnumerable<string> IsInRoleOffenders(IEnumerable<SourceLine> lines)
        => lines.Where(l => l.Text.Contains("IsInRole(", StringComparison.Ordinal)).Select(l => l.Location);

    private static IEnumerable<string> AdminLiteralOffenders(IEnumerable<SourceLine> lines)
        => lines
            .Where(l => l.File != RuleFile && l.File != WellKnownRolesFile)
            .Where(l => !AllowedAdminLiteralLines.Contains((l.File, l.Text.Trim())))
            .Where(l => AdminLiteral.IsMatch(l.Text))
            .Select(l => l.Location);

    private static IEnumerable<string> WellKnownAdminConstantOffenders(IEnumerable<SourceLine> lines)
        => lines
            .Where(l => l.File is not (WellKnownRolesFile or EmsUmSeedFile or UmHostSeedFile))
            .Where(l => WellKnownAdminConstant.IsMatch(l.Text))
            .Select(l => l.Location);

    private static IEnumerable<string> RoleClaimOffenders(IEnumerable<SourceLine> lines)
        => lines
            .Where(l => !RoleClaimFiles.Contains(l.File))
            .Where(l => !l.Text.TrimStart().StartsWith("RoleClaimType =", StringComparison.Ordinal))
            .Where(l => RoleClaimRead.IsMatch(l.Text))
            .Select(l => l.Location);

    private static IEnumerable<string> PolicyLiteralOffenders(IEnumerable<SourceLine> lines)
        => lines.Where(l => PolicyLiteral.IsMatch(l.Text)).Select(l => l.Location);

    /// <summary>A line with an admin literal that has another admin literal within the five lines before it.</summary>
    private static IEnumerable<string> PrivateAdminListOffenders(IEnumerable<SourceLine> lines)
    {
        foreach (var file in lines.Where(l => l.File is not (RuleFile or WellKnownRolesFile)).GroupBy(l => l.File))
        {
            var hits = file.Where(l => AdminLiteral.IsMatch(l.Text)).ToList();
            for (var i = 1; i < hits.Count; i++)
            {
                if (hits[i].Number - hits[i - 1].Number <= 5)
                    yield return hits[i].Location;
            }
        }
    }

    /// <summary>
    /// For a file that calls <c>IsMenuAllowedAsync</c>: every menu key it names (a <c>const string ...MenuKey</c>, or a
    /// <c>.Key == "..."</c> comparison) that is neither admin-level nor ordinary. A caller with no key it can read is
    /// reported too, so a new check cannot hide its key.
    /// </summary>
    private static IEnumerable<string> UnclassifiedMenuKeys(string file, IReadOnlyList<SourceLine> lines)
    {
        if (file.EndsWith("/PermissionEvaluator.cs", StringComparison.Ordinal)
            || file.EndsWith("/IPermissionEvaluator.cs", StringComparison.Ordinal)
            || !lines.Any(l => l.Text.Contains("IsMenuAllowedAsync(", StringComparison.Ordinal)))
        {
            return [];
        }

        var keys = new List<string>();
        foreach (var line in lines)
        {
            foreach (Match match in MenuKeyConstant.Matches(line.Text))
            {
                keys.Add(match.Groups["literal"].Success
                    ? match.Groups["literal"].Value
                    : AdminLevelAccessConstant(match.Groups["member"].Value) ?? $"AdminLevelAccess.{match.Groups["member"].Value}");
            }

            foreach (Match match in MenuKeyComparison.Matches(line.Text))
                keys.Add(match.Groups["literal"].Value);
        }

        if (keys.Count == 0)
            return [$"{file}: no menu key found"];

        return keys
            .Distinct(StringComparer.Ordinal)
            .Where(key => !AdminLevelAccess.AdminLevelMenuKeys.Contains(key) && !OrdinaryMenuPermissionKeys.Contains(key))
            .Select(key => $"{file}: {key}")
            .ToList();
    }

    private static string? AdminLevelAccessConstant(string member)
        => typeof(AdminLevelAccess).GetField(member, BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue() as string;

    private static IEnumerable<string> RoleAttributeOffenders(IEnumerable<Type> controllers)
        => controllers
            .SelectMany(AuthorizeAttributes)
            .Where(x => !string.IsNullOrWhiteSpace(x.Attribute.Roles))
            .Select(x => $"{x.Where}: Roles = {x.Attribute.Roles}");

    private static IEnumerable<(string Where, AuthorizeAttribute Attribute)> AuthorizeAttributes(Type controller)
    {
        foreach (var attribute in controller.GetCustomAttributes<AuthorizeAttribute>(inherit: true))
            yield return (controller.Name, attribute);

        var actions = controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        foreach (var action in actions)
        {
            foreach (var attribute in action.GetCustomAttributes<AuthorizeAttribute>(inherit: true))
                yield return ($"{controller.Name}.{action.Name}", attribute);
        }
    }

    private static IEnumerable<Type> ControllerTypes(Assembly assembly)
        => assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && typeof(ControllerBase).IsAssignableFrom(t));

    private static async Task<List<string>> UnregisteredPolicies(IEnumerable<string> names, IAuthorizationPolicyProvider policies)
    {
        var missing = new List<string>();
        foreach (var name in names)
        {
            if (await policies.GetPolicyAsync(name) is null)
                missing.Add(name);
        }

        return missing;
    }

    /// <summary>EMS.API's authorisation set-up (the only place it registers policies), with a throwaway signing key.</summary>
    private static ServiceProvider BuildEmsAuthorization()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = "ems-architecture-tests",
                ["Jwt:Audience"] = "ems-architecture-tests",
                ["Jwt:SigningKey"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddUserManagementJwtAuthentication(configuration);
        return services.BuildServiceProvider();
    }

    private static IEnumerable<SourceLine> Planted(params string[] lines)
        => lines
            .Select((text, index) => new SourceLine("Planted.cs", index + 1, text))
            .Where(l => !IsCommentLine(l.Text));

    private static IEnumerable<SourceLine> SourceLines()
    {
        foreach (var project in ScannedProjects)
        {
            var root = Path.Combine(RepoRoot, project);
            Assert.That(Directory.Exists(root), Is.True, $"Scanned project folder is missing: {project}");

            foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                var file = Path.GetRelativePath(RepoRoot, path).Replace('\\', '/');
                var segments = file.Split('/');
                if (segments.Contains("obj") || segments.Contains("bin") || segments.Any(s => s.Contains("Tests", StringComparison.Ordinal)))
                    continue;

                var lines = File.ReadAllLines(path);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (!IsCommentLine(lines[i]))
                        yield return new SourceLine(file, i + 1, lines[i]);
                }
            }
        }
    }

    private static bool IsCommentLine(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("//", StringComparison.Ordinal)
               || trimmed.StartsWith("/*", StringComparison.Ordinal)
               || trimmed.StartsWith('*');
    }

    // Planted controllers for the AT-1 self-check. They are not in EMS.API or UM.API, so the real scan never sees them.
    [Authorize(Roles = "Admin")]
    private sealed class PlantedClassRolesController : ControllerBase
    {
        public void Get()
        {
        }
    }

    private sealed class PlantedActionRolesController : ControllerBase
    {
        [Authorize(Policy = AuthorizationPolicyNames.AdminAccess)]
        public void Get()
        {
        }

        [Authorize(Roles = "ADMIN")]
        public void Delete()
        {
        }
    }
}
