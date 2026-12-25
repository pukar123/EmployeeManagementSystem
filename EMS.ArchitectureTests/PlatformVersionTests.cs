using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace EMS.ArchitectureTests;

/// <summary>
/// B21 static checks: every project targets the same .NET version, the EF Core, ASP.NET Core and
/// Microsoft.Extensions packages (and the Microsoft.Bcl.Cryptography pin) move together on one version, the CI dotnet-ef tool and both model snapshots use
/// that version (B24's "the SDK, EF packages and tool manifest move together"), and both .NET Dockerfiles use the
/// same .NET images, pinned by digest.
/// </summary>
public sealed class PlatformVersionTests
{
    private const string TargetFramework = "net10.0";
    private const string ImageTagPrefix = "10.0";

    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    private static readonly Regex PlatformPackage = new(@"^Microsoft\.((EntityFrameworkCore|AspNetCore|Extensions)(\.|$)|Bcl\.Cryptography$)");
    private static readonly Regex EfToolInstall = new(@"dotnet tool install --global dotnet-ef --version (?<version>\S+)");
    private static readonly Regex EfToolStepName = new(@"(?m)^\s*- name: Install dotnet-ef (?<version>\S+)\s*$");
    private static readonly Regex SnapshotProductVersion = new(@"HasAnnotation\(""ProductVersion"", ""(?<version>[^""]+)""\)");
    private static readonly Regex DotNetFrom = new(@"(?m)^FROM (?<image>mcr\.microsoft\.com/dotnet/(?<kind>sdk|aspnet):(?<tag>[^@\s]+))@sha256:(?<digest>[0-9a-f]{64}) AS \w+\s*$");

    private static readonly string[] DotNetDockerfiles =
    [
        "EMS.API/Dockerfile",
        "Pukar.Usermanagement/Pukar.Usermanagement.Host/Dockerfile",
    ];

    private static readonly string[] Snapshots =
    [
        "EMS.Domain/Database/Migrations/AppDbContextModelSnapshot.cs",
        "Pukar.Usermanagement/Pukar.Usermanagement.Domain/Migrations/UserManagementDbContextModelSnapshot.cs",
    ];

    private static IReadOnlyList<string> ProjectFiles() =>
        Directory.EnumerateFiles(RepoRoot, "*.csproj", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(RepoRoot, f).Replace('\\', '/'))
            .Where(f => !f.Split('/').Any(part => part is "bin" or "obj" or "node_modules" or "artifacts"))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();

    private static IReadOnlyList<(string Project, string Package, string Version)> PlatformReferences() =>
        ProjectFiles()
            .SelectMany(project => XDocument.Load(Path.Combine(RepoRoot, project))
                .Descendants("PackageReference")
                .Select(r => (Project: project, Package: (string?)r.Attribute("Include") ?? "", Version: (string?)r.Attribute("Version") ?? "")))
            .Where(r => PlatformPackage.IsMatch(r.Package))
            .ToList();

    private static string PlatformVersion()
    {
        var versions = PlatformReferences().Select(r => r.Version).Distinct().ToList();
        Assert.That(versions, Has.Count.EqualTo(1), "The platform packages must share one version.");
        return versions[0];
    }

    [Test]
    public void EveryProject_TargetsTheSameFramework()
    {
        var projects = ProjectFiles();
        Assert.That(projects, Has.Count.GreaterThanOrEqualTo(20), "The project files could not be found.");

        Assert.Multiple(() =>
        {
            foreach (var project in projects)
            {
                var frameworks = XDocument.Load(Path.Combine(RepoRoot, project))
                    .Descendants()
                    .Where(e => e.Name.LocalName is "TargetFramework" or "TargetFrameworks")
                    .Select(e => e.Value.Trim())
                    .ToList();
                Assert.That(frameworks, Is.EqualTo(new[] { TargetFramework }), $"{project} must target {TargetFramework} only.");
            }
        });
    }

    [Test]
    public void PlatformPackages_ShareOneVersion()
    {
        var references = PlatformReferences();
        Assert.That(references, Has.Count.GreaterThanOrEqualTo(40), "The platform package references could not be read.");

        var byVersion = references
            .GroupBy(r => r.Version)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(r => $"{r.Package} ({r.Project})"))}")
            .ToList();

        Assert.That(byVersion, Has.Count.EqualTo(1), "Every Microsoft.EntityFrameworkCore*, Microsoft.AspNetCore*, Microsoft.Extensions* and Microsoft.Bcl.Cryptography reference must have the same version:\n" + string.Join("\n", byVersion));
        Assert.That(references[0].Version, Does.StartWith(ImageTagPrefix + "."), $"The platform packages must be on {ImageTagPrefix}.x.");
    }

    [Test]
    public void CiDotnetEfTool_MatchesTheEfCorePackages()
    {
        var workflow = File.ReadAllText(Path.Combine(RepoRoot, ".github", "workflows", "ci.yml"));
        var installs = EfToolInstall.Matches(workflow).Select(m => m.Groups["version"].Value).ToList();
        var stepNames = EfToolStepName.Matches(workflow).Select(m => m.Groups["version"].Value).ToList();
        var version = PlatformVersion();

        Assert.Multiple(() =>
        {
            Assert.That(installs, Is.Not.Empty, "ci.yml must install dotnet-ef with --version.");
            Assert.That(installs, Is.All.EqualTo(version), "The CI dotnet-ef version must equal the EF Core package version.");
            Assert.That(stepNames, Is.Not.Empty, "The CI step must be named \"Install dotnet-ef <version>\".");
            Assert.That(stepNames, Is.All.EqualTo(version), "The CI step name must show the dotnet-ef version.");
        });
    }

    [Test]
    public void ModelSnapshots_RecordTheEfCorePackageVersion()
    {
        var version = PlatformVersion();

        Assert.Multiple(() =>
        {
            foreach (var snapshot in Snapshots)
            {
                var match = SnapshotProductVersion.Match(File.ReadAllText(Path.Combine(RepoRoot, snapshot)));
                Assert.That(match.Success, Is.True, $"{snapshot} has no ProductVersion annotation.");
                Assert.That(match.Groups["version"].Value, Is.EqualTo(version), $"{snapshot} ProductVersion must equal the EF Core package version.");
            }
        });
    }

    [Test]
    public void DotNetDockerfiles_UseTheSamePinnedDotNetImages()
    {
        var images = DotNetDockerfiles.ToDictionary(
            file => file,
            file => DotNetFrom.Matches(File.ReadAllText(Path.Combine(RepoRoot, file)))
                .Select(m => (Kind: m.Groups["kind"].Value, Tag: m.Groups["tag"].Value, Reference: m.Value.Trim()))
                .ToList());

        Assert.Multiple(() =>
        {
            foreach (var (file, froms) in images)
            {
                Assert.That(froms.Select(f => f.Kind), Is.EqualTo(new[] { "sdk", "aspnet" }), $"{file} must build on dotnet/sdk and run on dotnet/aspnet, both pinned by digest.");
                Assert.That(froms.Select(f => f.Tag), Is.All.StartWith(ImageTagPrefix), $"{file} must use .NET {ImageTagPrefix} images.");
            }

            var first = images[DotNetDockerfiles[0]].Select(f => f.Reference.Split(" AS ")[0]);
            var second = images[DotNetDockerfiles[1]].Select(f => f.Reference.Split(" AS ")[0]);
            Assert.That(second, Is.EqualTo(first), "Both .NET Dockerfiles must use the same images and digests.");
        });
    }

    [Test]
    public void GlobalJson_PinsTheSdkBandOfTheTargetFramework()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot, "global.json")));
        var sdk = document.RootElement.GetProperty("sdk");

        Assert.Multiple(() =>
        {
            Assert.That(sdk.GetProperty("version").GetString(), Does.StartWith(ImageTagPrefix + "."), $"global.json must pin a .NET {ImageTagPrefix} SDK.");
            Assert.That(sdk.GetProperty("rollForward").GetString(), Is.EqualTo("latestFeature"), "global.json must stay on the .NET 10 SDK band (never roll to a newer major).");
        });
    }

    [Test]
    public void IdentityModelPackages_ResolveToOneVersion()
    {
        // B21 review C3: the Microsoft.IdentityModel* and System.IdentityModel* packages must be one version across the
        // family (mismatches cause IDX and MissingMethod errors). Read from EMS.API's restore output, which holds the
        // whole graph the API ships, transitive packages included.
        var assets = Path.Combine(RepoRoot, "EMS.API", "obj", "project.assets.json");
        Assert.That(File.Exists(assets), Is.True, "Restore EMS.API first: obj/project.assets.json is missing.");

        using var document = JsonDocument.Parse(File.ReadAllText(assets));
        var family = document.RootElement.GetProperty("libraries").EnumerateObject()
            .Select(library => library.Name.Split('/'))
            .Where(parts => parts[0].StartsWith("Microsoft.IdentityModel.", StringComparison.Ordinal)
                            || parts[0].StartsWith("System.IdentityModel.", StringComparison.Ordinal))
            .Select(parts => $"{parts[0]} {parts[1]}")
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        Assert.That(family, Is.Not.Empty, "No IdentityModel packages found in EMS.API's restore output.");
        var versions = family.Select(name => name.Split(' ')[1]).Distinct().ToList();
        Assert.That(versions, Has.Count.EqualTo(1), "The IdentityModel packages must share one version:\n" + string.Join("\n", family));
    }
}
