using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using EMS.Application.Services.Compliance;
using NetArchTest.Rules;

namespace EMS.ArchitectureTests;

/// <summary>
/// B20 AC-54: every compliance check in EMS.Application is registered in <c>EMS.API/Program.cs</c> (one
/// <c>AddScoped&lt;IComplianceCheck, X&gt;()</c> line each), keys and sort orders are unique, and no check reaches past
/// the repositories (no DbContext, nothing from EMS.Infrastructure).
/// </summary>
public sealed class ComplianceCheckRegistrationTests
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    private static readonly Regex Registration = new(
        @"AddScoped<\s*IComplianceCheck\s*,\s*(?<type>[A-Za-z_][A-Za-z0-9_.]*)\s*>\s*\(\s*\)",
        RegexOptions.CultureInvariant);

    private static readonly Assembly Application = typeof(IComplianceCheck).Assembly;

    private static IReadOnlyList<Type> CheckTypes()
        => Application.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IComplianceCheck).IsAssignableFrom(t))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

    // Round 2 (Tester D1): no test holds the number of checks. Adding one is one class plus one registration line, and
    // every test below works from the checks it finds.
    [Test]
    public void ChecksAreFound()
        => Assert.That(CheckTypes(), Is.Not.Empty);

    [Test]
    public void EveryCheck_IsRegisteredInProgram_Once()
    {
        var program = File.ReadAllText(Path.Combine(RepoRoot, "EMS.API", "Program.cs"));
        var registered = Registration.Matches(program)
            .Select(m => m.Groups["type"].Value.Split('.').Last())
            .ToList();

        Assert.Multiple(() =>
        {
            foreach (var type in CheckTypes())
                Assert.That(registered.Count(r => r == type.Name), Is.EqualTo(1), $"{type.Name} must be registered once in Program.cs");
            Assert.That(registered.Except(CheckTypes().Select(t => t.Name)), Is.Empty, "Program.cs registers a check that does not exist");
        });
    }

    [Test]
    public void KeysAndSortOrders_AreUnique_AndKeysAreKebabCase()
    {
        // The keys and sort orders are fixed values, so they can be read without the checks' dependencies.
        var checks = CheckTypes().Select(t => (IComplianceCheck)RuntimeHelpers.GetUninitializedObject(t)).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(checks.Select(c => c.Key), Is.Unique);
            Assert.That(checks.Select(c => c.SortOrder), Is.Unique);
            foreach (var check in checks)
                Assert.That(check.Key, Does.Match("^[a-z]+(-[a-z]+)*$"), check.GetType().Name);
        });
    }

    [Test]
    public void Checks_DoNotUseTheDbContextOrInfrastructure()
    {
        var result = Types.InAssembly(Application)
            .That()
            .ImplementInterface(typeof(IComplianceCheck))
            .ShouldNot()
            .HaveDependencyOnAny("EMS.Infrastructure", "EMS.Domain.Database.AppDbContext", "Microsoft.EntityFrameworkCore.DbContext")
            .GetResult();

        Assert.That(result.IsSuccessful, Is.True, string.Join(", ", result.FailingTypeNames ?? []));
    }
}
