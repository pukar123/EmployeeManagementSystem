using System.Globalization;
using System.Text.RegularExpressions;
using EMS.Application.Services.Compliance;
using EMS.Application.UnitTests.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using MockQueryable;
using Moq;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>
/// B20: shared seed builders for the compliance check tests. The clock is 2026-12-23T10:00:00Z (requirements §12).
/// In-memory queries follow navigation properties, so the builders wire them (manager, direct reports, link employee,
/// balance employee and leave type) the way EF Core would load them.
/// </summary>
internal static class ComplianceTestData
{
    public const int Org = 1;
    public const int OtherOrg = 2;

    public static readonly DateTime Now = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

    private static readonly Regex Digit = new(@"\d", RegexOptions.CultureInvariant);
    private static readonly Regex DaysValue = new(@"days=\d+", RegexOptions.CultureInvariant);

    public static ComplianceCheckContext Context(ComplianceCheckOptions? options = null, int organizationId = Org)
        => new(organizationId, Now, Now.Date, options ?? new ComplianceCheckOptions());

    public static DateTime Utc(int year, int month, int day, int hour = 0, int minute = 0, int second = 0)
        => new(year, month, day, hour, minute, second, DateTimeKind.Utc);

    public static Employee Emp(
        int id,
        string firstName,
        EmploymentStatus status = EmploymentStatus.Active,
        bool archived = false,
        int? managerId = null,
        string? key = null,
        int organizationId = Org)
        => new()
        {
            Id = id,
            OrganizationId = organizationId,
            ManagerId = managerId,
            EmployeeNumber = $"E{id:000}",
            FirstName = firstName,
            LastName = "Tester",
            Email = $"{firstName.ToLowerInvariant()}{id}@example.test",
            EmploymentStatus = status,
            IsActive = status != EmploymentStatus.Terminated,
            IsArchived = archived,
            ArchivedAtUtc = archived ? Utc(2026, 6, 1) : null,
            ExternalIdentityKey = key,
        };

    /// <summary>Sets <c>Manager</c> and <c>DirectReports</c> from the manager ids, as EF Core would load them.</summary>
    public static List<Employee> WireManagers(params Employee[] employees)
    {
        var byId = employees.ToDictionary(e => e.Id);
        foreach (var employee in employees)
        {
            if (employee.ManagerId is int managerId && byId.TryGetValue(managerId, out var manager))
            {
                employee.Manager = manager;
                manager.DirectReports.Add(employee);
            }
        }

        return employees.ToList();
    }

    public static Mock<IBaseRepository<T>> Repository<T>(IEnumerable<T> items)
        where T : class
    {
        var list = items.ToList();
        var mock = new Mock<IBaseRepository<T>>();
        mock.Setup(r => r.GetQueryable()).Returns(() => list.BuildMock());
        return mock;
    }

    public static FakeLeaveLedgerRepository Ledger(IEnumerable<LeaveLedgerEntry> entries)
    {
        var ledger = new FakeLeaveLedgerRepository();
        ledger.Entries.AddRange(entries);
        return ledger;
    }

    public static LeaveType NewLeaveType(int id, string name = "Annual leave", LeaveUnit unit = LeaveUnit.Days, bool active = true, int organizationId = Org)
        => new() { Id = id, OrganizationId = organizationId, Name = name, Unit = unit, IsActive = active };

    public static LeaveBalance NewBalance(int id, Employee employee, LeaveType leaveType)
        => new()
        {
            Id = id,
            OrganizationId = employee.OrganizationId,
            EmployeeId = employee.Id,
            Employee = employee,
            LeaveTypeId = leaveType.Id,
            LeaveType = leaveType,
        };

    private static long _nextEntryId = 10_000;

    /// <summary>A manual change (or any entry) on <paramref name="balance"/>, recorded by <paramref name="recordedByUserId"/>.</summary>
    public static LeaveLedgerEntry NewEntry(
        LeaveBalance balance,
        int? recordedByUserId,
        decimal amount,
        DateTime recordedAtUtc,
        LeaveLedgerEntryType type = LeaveLedgerEntryType.Adjustment,
        LeaveLedgerSource source = LeaveLedgerSource.ManualAdjustment,
        long? reversesEntryId = null,
        string reason = "Seeded manual change for B20 tests.")
        => new()
        {
            Id = Interlocked.Increment(ref _nextEntryId),
            OrganizationId = balance.OrganizationId,
            LeaveBalanceId = balance.Id,
            LeaveBalance = balance,
            EmployeeId = balance.EmployeeId,
            LeaveTypeId = balance.LeaveTypeId,
            EntryType = type,
            Source = source,
            Amount = amount,
            EffectiveDate = recordedAtUtc.Date,
            RecordedAtUtc = recordedAtUtc,
            RecordedByUserId = recordedByUserId,
            ReversesEntryId = reversesEntryId,
            Reason = reason,
        };

    public static string Key(int userId) => userId.ToString(CultureInfo.InvariantCulture);

    /// <summary>AC-8: exactly one sentence (one full stop, at the end), at most 160 characters, no "Id" text.</summary>
    public static void AssertOneSentence(string whyItMatters)
    {
        Assert.Multiple(() =>
        {
            Assert.That(whyItMatters, Does.EndWith("."), whyItMatters);
            Assert.That(whyItMatters.Count(c => c is '.' or '!' or '?'), Is.EqualTo(1), whyItMatters);
            Assert.That(whyItMatters.Length, Is.LessThanOrEqualTo(160), whyItMatters);
            Assert.That(whyItMatters, Does.Not.Contain("Id"), whyItMatters);
        });
    }

    /// <summary>
    /// AC-6: the Fix route starts with "/" and holds no digit except the configured numbers in <c>days=</c>, so no seeded
    /// id can be in it.
    /// </summary>
    public static void AssertFixRouteHasNoIds(string fixRoute, IEnumerable<int> seededIds)
    {
        var withoutDays = DaysValue.Replace(fixRoute, "days=");
        Assert.Multiple(() =>
        {
            Assert.That(fixRoute, Does.StartWith("/"));
            Assert.That(Digit.IsMatch(withoutDays), Is.False, $"{fixRoute} holds a number other than days=");
            foreach (var id in seededIds.Where(id => id >= 10))
                Assert.That(withoutDays, Does.Not.Contain(id.ToString(CultureInfo.InvariantCulture)), fixRoute);
        });
    }
}
