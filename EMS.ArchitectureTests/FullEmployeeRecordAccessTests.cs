using System.Text.RegularExpressions;

namespace EMS.ArchitectureTests;

/// <summary>
/// B29 R5: <c>EmployeeMapper.ToResponse</c> builds the full employee record (date of birth, phone, email, archive
/// reason, retention date). In EMS.Application only the files on <see cref="AllowedFiles"/> may use it, as a call or a
/// method group. Each one's reads are behind <c>IEmployeeAccessService</c> (in the controller or the service).
/// A new caller fails here so that a reviewer checks its endpoint is guarded. This is a review prompt, not proof:
/// the access tests (for example <c>SiteStaffAccessTests</c>) are the proof.
/// </summary>
public sealed class FullEmployeeRecordAccessTests
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    /// <summary>Paths relative to EMS.Application, with forward slashes.</summary>
    private static readonly string[] AllowedFiles =
    [
        "Mapping/EmployeeMapper.cs",
        "Services/Employees/EmployeeService.cs",
        "Services/Employees/EmployeeLifecycleService.cs",
        "Services/Employees/EmployeeTransferService.cs",
        "Services/EmployeeSites/EmployeeSiteService.cs",
    ];

    // The mapper's own definition says "ToResponse(Employee entity)" without the class name, so it never matches;
    // "using static ...EmployeeMapper" is matched too, because it would hide later calls from this scan.
    private static readonly Regex FullRecordUse = new(
        @"\bEmployeeMapper\s*\.\s*ToResponse\b|using\s+static\s+[\w.]*\bEmployeeMapper\b",
        RegexOptions.CultureInvariant);

    [Test]
    public void FullEmployeeRecord_IsOnlyBuiltInAllowedFiles()
    {
        var applicationRoot = Path.Combine(RepoRoot, "EMS.Application");
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(applicationRoot, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(applicationRoot, file).Replace('\\', '/');
            if (relative.StartsWith("obj/", StringComparison.Ordinal)
                || relative.StartsWith("bin/", StringComparison.Ordinal)
                || AllowedFiles.Contains(relative, StringComparer.Ordinal))
            {
                continue;
            }

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith('*'))
                    continue;

                if (FullRecordUse.IsMatch(lines[i]))
                    offenders.Add($"EMS.Application/{relative}:{i + 1}");
            }
        }

        Assert.That(
            offenders,
            Is.Empty,
            "EmployeeMapper.ToResponse returns the full employee record (date of birth, phone, email, archive reason). " +
            "Put the endpoint that returns it behind IEmployeeAccessService.EnsureCanViewEmployeesAsync (or a stronger " +
            "check), add an access test for it, then add the file to AllowedFiles in FullEmployeeRecordAccessTests. " +
            "If the screen needs less, return a smaller DTO instead.");
    }

    [Test]
    public void AllowedFiles_AllExistAndStillUseTheFullRecord()
    {
        var applicationRoot = Path.Combine(RepoRoot, "EMS.Application");

        Assert.Multiple(() =>
        {
            foreach (var relative in AllowedFiles.Where(f => f != "Mapping/EmployeeMapper.cs"))
            {
                var path = Path.Combine(applicationRoot, relative);
                Assert.That(File.Exists(path), Is.True, $"EMS.Application/{relative} is on the allow-list but does not exist.");
                if (File.Exists(path))
                {
                    Assert.That(FullRecordUse.IsMatch(File.ReadAllText(path)), Is.True,
                        $"EMS.Application/{relative} no longer uses EmployeeMapper.ToResponse: take it off the allow-list.");
                }
            }
        });
    }
}
