using System.Text.RegularExpressions;
using EMS.Application.Services.Authorization;

namespace EMS.ArchitectureTests;

/// <summary>
/// B28 AC-30: the admin role keys and admin-level menu keys live in one Application definition,
/// <see cref="AdminLevelAccess"/>. No other EMS.Application source file writes the <c>"leave.admin"</c>,
/// <c>"attendance.admin"</c> or <c>"documents.admin"</c> literal (comments aside), so the leave, attendance and document
/// admin services and the role grant guard cannot drift apart. The seed (EMS.API) and tests are not checked.
/// </summary>
public sealed class AdminLevelAccessTests
{
    private const string DefinitionFile = "Services/Authorization/AdminLevelAccess.cs";

    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    private static readonly Regex AdminLevelMenuLiteral = new(
        "\"(leave\\.admin|attendance\\.admin|documents\\.admin)\"",
        RegexOptions.CultureInvariant);

    [Test]
    public void AdminLevelMenuKeys_AreOnlyWrittenInTheDefinition()
    {
        var applicationRoot = Path.Combine(RepoRoot, "EMS.Application");
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(applicationRoot, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(applicationRoot, file).Replace('\\', '/');
            if (relative.StartsWith("obj/", StringComparison.Ordinal)
                || relative.StartsWith("bin/", StringComparison.Ordinal)
                || relative == DefinitionFile)
            {
                continue;
            }

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith('*'))
                    continue;

                if (AdminLevelMenuLiteral.IsMatch(lines[i]))
                    offenders.Add($"EMS.Application/{relative}:{i + 1}");
            }
        }

        Assert.That(
            offenders,
            Is.Empty,
            "Use AdminLevelAccess.LeaveAdminMenuKey, AttendanceAdminMenuKey or DocumentAdminMenuKey instead of the literal.");
    }

    [Test]
    public void Definition_HoldsTheAdminRoleKeysAndTheThreeAdminLevelMenus()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AdminLevelAccess.AdminRoleKeys, Is.EquivalentTo(new[] { "ADMIN", "ADMINISTRATOR" }));
            Assert.That(
                AdminLevelAccess.AdminLevelMenuKeys,
                Is.EquivalentTo(new[] { "leave.admin", "attendance.admin", "documents.admin" }));
            Assert.That(AdminLevelAccess.AdminLevelCapabilityKeys, Is.Empty, "B28 N3: no capability is admin-level yet.");
            Assert.That(File.Exists(Path.Combine(RepoRoot, "EMS.Application", DefinitionFile)), Is.True);
        });
    }
}
