using EMS.Application.Services.Compliance.Checks;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using static EMS.Application.UnitTests.Compliance.ComplianceTestData;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>B20 C1 (AC-12, AC-13): employees with no current manager.</summary>
public sealed class EmployeesWithoutManagerCheckTests
{
    /// <summary>
    /// The §12.1 C1 seed: A, C, G, H and S are counted (5). B has a manager, D is Inactive, E Terminated, F archived,
    /// M is at the top of a reporting line (manages B), T and R are G's and H's managers (Terminated, archived), and
    /// O2-X is in another organisation.
    /// </summary>
    public static List<Employee> C1Seed() => WireManagers(
        Emp(1, "A"),
        Emp(2, "B", managerId: 9),
        Emp(3, "C", EmploymentStatus.Preboarding),
        Emp(4, "D", EmploymentStatus.Inactive),
        Emp(5, "E", EmploymentStatus.Terminated),
        Emp(6, "F", archived: true),
        Emp(7, "G", managerId: 11),
        Emp(8, "H", managerId: 12),
        Emp(9, "M"),
        Emp(10, "S", managerId: 10),
        Emp(11, "T", EmploymentStatus.Terminated),
        Emp(12, "R", archived: true),
        Emp(13, "X", organizationId: OtherOrg));

    [Test]
    public async Task C1Seed_CountsFive()
    {
        var seed = C1Seed();
        var check = new EmployeesWithoutManagerCheck(Repository(seed).Object);

        var outcome = await check.RunAsync(Context(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Count, Is.EqualTo(5));
            Assert.That(outcome.CountText, Is.EqualTo("5 employees"));
            Assert.That(outcome.Text.Title, Is.EqualTo("Employees with no manager"));
            Assert.That(outcome.Text.FixRoute, Is.EqualTo("/employees?manager=none"));
        });
        AssertOneSentence(outcome.Text.WhyItMatters);
        AssertFixRouteHasNoIds(outcome.Text.FixRoute, seed.Select(e => e.Id));
    }

    [Test]
    public async Task ManagerWhoIsInactive_CountsTheReport()
    {
        var seed = WireManagers(Emp(20, "Q", managerId: 21), Emp(21, "N", EmploymentStatus.Inactive));
        var check = new EmployeesWithoutManagerCheck(Repository(seed).Object);

        var outcome = await check.RunAsync(Context(), CancellationToken.None);

        Assert.That(outcome.Count, Is.EqualTo(1));
        Assert.That(outcome.CountText, Is.EqualTo("1 employee"));
    }

    [TestCase(EmploymentStatus.Terminated, false)]
    [TestCase(EmploymentStatus.Inactive, false)]
    [TestCase(EmploymentStatus.Active, true)]
    public async Task ManagerWhoHasLeftOrIsAway_CountsTheReport(EmploymentStatus managerStatus, bool managerArchived)
    {
        var seed = WireManagers(Emp(30, "Report", managerId: 31), Emp(31, "Boss", managerStatus, archived: managerArchived));
        var check = new EmployeesWithoutManagerCheck(Repository(seed).Object);

        var outcome = await check.RunAsync(Context(), CancellationToken.None);

        // The boss is current only in the Active, not archived case, and is then at the top of the line (left out).
        var expected = managerStatus == EmploymentStatus.Active && !managerArchived ? 0 : 1;
        Assert.That(outcome.Count, Is.EqualTo(expected));
    }

    [TestCase(EmploymentStatus.Terminated, false)]
    [TestCase(EmploymentStatus.Inactive, false)]
    [TestCase(EmploymentStatus.Active, true)]
    public async Task TeamLeadWhoseOwnManagerHasLeft_IsCounted_TheirReportIsNot(EmploymentStatus headStatus, bool headArchived)
    {
        // Round 2 (review C1): only someone with no manager set at all is the top of a line. A lead who still has staff
        // but whose own manager has left (or is away) has nobody to approve their leave.
        var seed = WireManagers(
            Emp(50, "Head", headStatus, archived: headArchived),
            Emp(51, "Lead", managerId: 50),
            Emp(52, "Report", managerId: 51));
        var check = new EmployeesWithoutManagerCheck(Repository(seed).Object);

        var outcome = await check.RunAsync(Context(), CancellationToken.None);

        Assert.That(outcome.Count, Is.EqualTo(1), "the lead only");
    }

    [Test]
    public async Task TopOfALine_WithNoManagerSet_IsLeftOut_ButALeadWhoManagesThemselvesIsCounted()
    {
        var seed = WireManagers(
            Emp(60, "Top"),
            Emp(61, "UnderTop", managerId: 60),
            Emp(62, "SelfLead", managerId: 62),
            Emp(63, "UnderSelfLead", managerId: 62));
        var check = new EmployeesWithoutManagerCheck(Repository(seed).Object);

        var outcome = await check.RunAsync(Context(), CancellationToken.None);

        Assert.That(outcome.Count, Is.EqualTo(1), "SelfLead only; Top has no manager set and has staff");
    }

    [Test]
    public async Task OwnManager_IsCounted_AndIsNotTopOfALine()
    {
        var seed = WireManagers(Emp(40, "Self", managerId: 40));
        var check = new EmployeesWithoutManagerCheck(Repository(seed).Object);

        var outcome = await check.RunAsync(Context(), CancellationToken.None);

        Assert.That(outcome.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task NoEmployees_IsZero()
    {
        var check = new EmployeesWithoutManagerCheck(Repository(new List<Employee>()).Object);

        var outcome = await check.RunAsync(Context(), CancellationToken.None);

        Assert.That(outcome.Count, Is.EqualTo(0));
        Assert.That(outcome.CountText, Is.EqualTo("0 employees"));
    }
}
