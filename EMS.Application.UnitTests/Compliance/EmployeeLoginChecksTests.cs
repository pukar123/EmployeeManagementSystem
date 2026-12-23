using EMS.Application.Services.Compliance;
using EMS.Application.Services.Compliance.Checks;
using EMS.Application.Services.Employees;
using EMS.Application.Services.Integrations;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Moq;
using static EMS.Application.UnitTests.Compliance.ComplianceTestData;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>
/// B20 C5 (AC-22 to AC-24, AC-11): <c>EmployeesWithoutLoginCheckTests</c> and <c>EmployeesLoginDisabledCheckTests</c>
/// in one class (they share the seed). The fake gateway knows user 101 (active) and 102 (disabled).
/// </summary>
public sealed class EmployeeLoginChecksTests
{
    public static List<Employee> C5Seed() =>
    [
        Emp(1, "A"),
        Emp(2, "B", key: "101"),
        Emp(3, "C", key: "102"),
        Emp(4, "D", key: "  "),
        Emp(5, "E", key: "abc"),
        Emp(6, "F", key: "103"),
        Emp(7, "G", EmploymentStatus.Preboarding),
        Emp(8, "H", EmploymentStatus.Inactive),
        Emp(9, "I", archived: true),
        Emp(10, "J", EmploymentStatus.Terminated, key: "102"),
        Emp(11, "X", organizationId: OtherOrg),
    ];

    /// <summary>A gateway that knows 101 (active) and 102 (disabled), and records every call.</summary>
    public static Mock<IEmployeeUserManagementGateway> Gateway(List<IReadOnlyList<int>> calls)
    {
        var known = new Dictionary<int, EmployeeLinkedUserSnapshot>
        {
            [101] = new() { Id = 101, Email = "active@example.test", IsActive = true },
            [102] = new() { Id = 102, Email = "disabled@example.test", IsActive = false },
        };
        var gateway = new Mock<IEmployeeUserManagementGateway>();
        gateway.Setup(g => g.GetUsersByIdsAsync(It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<int> ids, CancellationToken _) =>
            {
                calls.Add(ids.ToList());
                return (IReadOnlyDictionary<int, EmployeeLinkedUserSnapshot>)known
                    .Where(x => ids.Contains(x.Key))
                    .ToDictionary(x => x.Key, x => x.Value);
            });
        return gateway;
    }

    [Test]
    public async Task WithoutLogin_C5Seed_CountsThree()
    {
        var seed = C5Seed();
        var outcome = await new EmployeesWithoutLoginCheck(Repository(seed).Object).RunAsync(Context(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Count, Is.EqualTo(3), "a, d (only spaces) and g (Preboarding)");
            Assert.That(outcome.CountText, Is.EqualTo("3 employees"));
            Assert.That(outcome.Text.FixRoute, Is.EqualTo("/employees?login=not_linked&scope=current"));
        });
        AssertOneSentence(outcome.Text.WhyItMatters);
        AssertFixRouteHasNoIds(outcome.Text.FixRoute, seed.Select(e => e.Id));
    }

    [Test]
    public async Task Disabled_C5Seed_CountsThree_WithOneGatewayCall()
    {
        var seed = C5Seed();
        var calls = new List<IReadOnlyList<int>>();
        var check = new EmployeesLoginDisabledCheck(Repository(seed).Object, Gateway(calls).Object);

        var outcome = await check.RunAsync(Context(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Count, Is.EqualTo(3), "c (disabled), e (not a number) and f (no such user)");
            Assert.That(outcome.Text.FixRoute, Is.EqualTo("/employees?login=disabled&scope=current"));
            Assert.That(calls, Has.Count.EqualTo(1));
            Assert.That(calls[0], Is.EquivalentTo(new[] { 101, 102, 103 }));
        });
        AssertOneSentence(outcome.Text.WhyItMatters);
        AssertFixRouteHasNoIds(outcome.Text.FixRoute, seed.Select(e => e.Id));
    }

    [Test]
    public async Task Disabled_NoKeys_MakesNoGatewayCall()
    {
        var calls = new List<IReadOnlyList<int>>();
        var check = new EmployeesLoginDisabledCheck(Repository([Emp(1, "A"), Emp(2, "B", key: "abc")]).Object, Gateway(calls).Object);

        var outcome = await check.RunAsync(Context(), CancellationToken.None);

        Assert.That(outcome.Count, Is.EqualTo(1), "the non-numeric key is a login that cannot be found");
        Assert.That(calls, Is.Empty);
    }

    [Test]
    public async Task Disabled_ActiveUserWhoIsOnlyLockedOut_IsNotCounted()
    {
        // B13 lockout lives on the User Management user and does not change IsActive, which is all the check reads.
        var calls = new List<IReadOnlyList<int>>();
        var check = new EmployeesLoginDisabledCheck(Repository([Emp(1, "Locked", key: "101")]).Object, Gateway(calls).Object);

        Assert.That((await check.RunAsync(Context(), CancellationToken.None)).Count, Is.EqualTo(0));
    }

    [Test]
    public async Task GatewayUnavailable_DisabledCouldNotRun_AndNoLoginStillCountsThree()
    {
        var seed = C5Seed();
        var gateway = new Mock<IEmployeeUserManagementGateway>();
        gateway.Setup(g => g.GetUsersByIdsAsync(It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UserManagementDependencyUnavailableException("User Management is unavailable."));
        var checks = new IComplianceCheck[]
        {
            new EmployeesWithoutLoginCheck(Repository(seed).Object),
            new EmployeesLoginDisabledCheck(Repository(seed).Object, gateway.Object),
        };

        var result = await ComplianceHealthServiceTests.Service(checks).RunAsync(Org);

        var noLogin = result.Checks.Single(x => x.Key == "employees-without-login");
        var disabled = result.Checks.Single(x => x.Key == "employees-login-disabled");
        Assert.Multiple(() =>
        {
            Assert.That(noLogin.Count, Is.EqualTo(3));
            Assert.That(noLogin.Status, Is.EqualTo("Attention"));
            Assert.That(disabled.Count, Is.Null);
            Assert.That(disabled.Severity, Is.Null);
            Assert.That(disabled.Status, Is.EqualTo("CouldNotRun"));
            Assert.That(disabled.Message, Is.EqualTo(ComplianceMessages.CouldNotRun));
            Assert.That(disabled.Title, Is.EqualTo("Employees whose login is disabled or missing"));
        });
    }
}
