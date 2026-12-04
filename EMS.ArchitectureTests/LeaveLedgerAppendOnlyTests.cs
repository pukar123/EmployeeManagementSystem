using System.Reflection;
using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;

namespace EMS.ArchitectureTests;

/// <summary>
/// B17 A-1 (AC 3): the application can only add leave ledger entries. Nothing in EMS.Application depends on
/// <c>IBaseRepository&lt;LeaveLedgerEntry&gt;</c> (which has Update and Remove), and <see cref="ILeaveLedgerRepository"/>
/// has no update or delete members. The SQL Server trigger is the database guard (SqlServer tests L-S2).
/// </summary>
public sealed class LeaveLedgerAppendOnlyTests
{
    private const BindingFlags AllMembers =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Assembly Application = typeof(EMS.Application.Services.Leave.LeaveLedgerService).Assembly;

    [Test]
    public void Application_NeverUsesTheGenericRepositoryForLedgerEntries()
    {
        var forbidden = typeof(IBaseRepository<LeaveLedgerEntry>);
        var offenders = new List<string>();

        // Every type, including compiler-generated ones (async state machines and closures hold locals as fields).
        foreach (var type in LoadableTypes(Application))
        {
            offenders.AddRange(type.GetFields(AllMembers)
                .Where(f => Mentions(f.FieldType, forbidden))
                .Select(f => $"{type.FullName}.{f.Name} (field)"));
            offenders.AddRange(type.GetProperties(AllMembers)
                .Where(p => Mentions(p.PropertyType, forbidden))
                .Select(p => $"{type.FullName}.{p.Name} (property)"));
            offenders.AddRange(type.GetConstructors(AllMembers)
                .SelectMany(c => c.GetParameters())
                .Where(p => Mentions(p.ParameterType, forbidden))
                .Select(p => $"{type.FullName} constructor parameter {p.Name}"));
            offenders.AddRange(type.GetMethods(AllMembers)
                .Where(m => Mentions(m.ReturnType, forbidden) || m.GetParameters().Any(p => Mentions(p.ParameterType, forbidden)))
                .Select(m => $"{type.FullName}.{m.Name} (method)"));
        }

        Assert.That(offenders, Is.Empty, "Use ILeaveLedgerRepository (add only), never IBaseRepository<LeaveLedgerEntry>.");
    }

    [Test]
    public void LedgerRepository_HasOnlyAddAndRead()
    {
        var repository = typeof(ILeaveLedgerRepository);
        var members = repository.GetMethods().Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(members, Is.EqualTo(new[] { "AddAsync", "GetQueryable" }));
            Assert.That(repository.GetInterfaces(), Is.Empty, "it must not extend IBaseRepository<T>");
            Assert.That(
                members.Any(n => n.StartsWith("Update", StringComparison.Ordinal) || n.StartsWith("Remove", StringComparison.Ordinal) || n.StartsWith("Delete", StringComparison.Ordinal)),
                Is.False);
        });
    }

    [Test]
    public void LedgerRepositoryImplementation_HasNoUpdateOrDeleteMembers()
    {
        var implementation = typeof(EMS.Infrastructure.Repositories.Implementations.LeaveLedgerRepository);
        var publicMethods = implementation.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(m => m.Name)
            .ToList();

        Assert.That(
            publicMethods.Where(n => n.StartsWith("Update", StringComparison.Ordinal) || n.StartsWith("Remove", StringComparison.Ordinal) || n.StartsWith("Delete", StringComparison.Ordinal)),
            Is.Empty);
    }

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t is not null).Cast<Type>();
        }
    }

    private static bool Mentions(Type type, Type forbidden)
    {
        if (type == forbidden)
            return true;
        if (type.HasElementType && Mentions(type.GetElementType()!, forbidden))
            return true;
        return type.IsGenericType && type.GetGenericArguments().Any(a => Mentions(a, forbidden));
    }
}
