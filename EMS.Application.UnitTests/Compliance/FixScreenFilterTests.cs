using EMS.Application.DTOs.Document;
using EMS.Application.DTOs.Employee;
using EMS.Application.Services.Compliance;
using EMS.Application.Services.Documents;
using EMS.Application.Services.Employees;
using EMS.Application.UnitTests.Leave;
using EMS.Domain.DbModels;
using Moq;
using Pukar.Shared;
using static EMS.Application.UnitTests.Compliance.ComplianceTestData;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>
/// B20 §7 (AC-27 to AC-29): the Fix screens' named filters list exactly what the checks counted, on the same seeds.
/// Also the existing directory login filters' new meaning (B20 N9): "not linked" is null or only spaces, and
/// "disabled" includes logins that cannot be found.
/// </summary>
public sealed class FixScreenFilterTests
{
    [Test]
    public async Task Directory_ManagerNone_C1Seed_ListsFive()
    {
        var result = await DirectoryService(EmployeesWithoutManagerCheckTests.C1Seed()).QueryAsync(DirectoryQuery(managerStatus: "none"));

        Assert.That(result.TotalCount, Is.EqualTo(5));
        Assert.That(result.Items.Select(x => x.FirstName), Is.EquivalentTo(new[] { "A", "C", "G", "H", "S" }));
    }

    [Test]
    public async Task Directory_ManagerNone_ListsATeamLeadWhoseManagerHasLeft()
    {
        var seed = ComplianceTestData.WireManagers(
            Emp(50, "Head", EMS.Domain.Enums.EmploymentStatus.Terminated),
            Emp(51, "Lead", managerId: 50),
            Emp(52, "Report", managerId: 51));

        var result = await DirectoryService(seed).QueryAsync(DirectoryQuery(managerStatus: "none"));

        Assert.That(result.Items.Select(x => x.FirstName), Is.EqualTo(new[] { "Lead" }));
    }

    [Test]
    public void Directory_ManagerNoneWithAManager_IsRefused()
    {
        var query = DirectoryQuery(managerStatus: "none");
        query.ManagerId = 9;

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => DirectoryService(EmployeesWithoutManagerCheckTests.C1Seed()).QueryAsync(query));
        Assert.That(ex!.Message, Is.EqualTo("ManagerStatus cannot be combined with ManagerId."));
    }

    [Test]
    public void Directory_UnknownManagerStatusOrScope_IsRefused()
    {
        Assert.ThrowsAsync<BusinessRuleException>(() => DirectoryService([]).QueryAsync(DirectoryQuery(managerStatus: "abc")));
        Assert.ThrowsAsync<BusinessRuleException>(() => DirectoryService([]).QueryAsync(DirectoryQuery(scope: "everyone")));
    }

    [Test]
    public async Task Directory_NotLinked_CurrentScope_C5Seed_ListsThree()
    {
        var result = await DirectoryService(EmployeeLoginChecksTests.C5Seed()).QueryAsync(DirectoryQuery(login: "not_linked", scope: "current"));

        Assert.That(result.TotalCount, Is.EqualTo(3));
        Assert.That(result.Items.Select(x => x.FirstName), Is.EquivalentTo(new[] { "A", "D", "G" }));
    }

    [Test]
    public async Task Directory_Disabled_CurrentScope_C5Seed_ListsThree_IncludingLoginsThatCannotBeFound()
    {
        var result = await DirectoryService(EmployeeLoginChecksTests.C5Seed()).QueryAsync(DirectoryQuery(login: "disabled", scope: "current"));

        Assert.That(result.TotalCount, Is.EqualTo(3));
        Assert.That(result.Items.Select(x => x.FirstName), Is.EquivalentTo(new[] { "C", "E", "F" }));
    }

    [Test]
    public async Task Directory_NotLinked_WithoutScope_StillListsInactiveEmployees()
    {
        // The existing filter keeps its meaning (every status) apart from treating a key of only spaces as no login.
        var result = await DirectoryService(EmployeeLoginChecksTests.C5Seed()).QueryAsync(DirectoryQuery(login: "not_linked"));

        Assert.That(result.Items.Select(x => x.FirstName), Is.EquivalentTo(new[] { "A", "D", "G", "H" }));
    }

    [Test]
    public async Task Directory_Disabled_WithoutScope_ListsTerminatedEmployeesWithADisabledLogin()
    {
        var result = await DirectoryService(EmployeeLoginChecksTests.C5Seed()).QueryAsync(DirectoryQuery(login: "disabled"));

        Assert.That(result.Items.Select(x => x.FirstName), Is.EquivalentTo(new[] { "C", "E", "F", "J" }));
    }

    [TestCase("soon", 4)]
    [TestCase("expired", 2)]
    [TestCase(" Soon ", 4)]
    public async Task Documents_ExpiryStatus_C2Seed(string expiry, int expected)
    {
        var page = await Documents(DocumentsExpiryCheckTests.C2Seed())
            .GetPageAsync(new DocumentListQueryModel { ExpiryStatus = expiry, OrganizationId = Org, Page = 1, PageSize = 25 });

        Assert.That(page.TotalCount, Is.EqualTo(expected));
    }

    [Test]
    public async Task Documents_NoExpiryStatus_ListsEveryDocument()
    {
        var seed = DocumentsExpiryCheckTests.C2Seed();
        var page = await Documents(seed).GetPageAsync(new DocumentListQueryModel { Page = 1, PageSize = 25 });

        Assert.That(page.TotalCount, Is.EqualTo(seed.Count));
    }

    [TestCase("later", null, DocumentService.ExpiryStatusMessage)]
    [TestCase("soon", null, DocumentService.ExpiryOrganizationMessage)]
    public void Documents_BadExpiryStatus_IsRefused(string expiry, int? organizationId, string message)
    {
        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => Documents([])
            .GetPageAsync(new DocumentListQueryModel { ExpiryStatus = expiry, OrganizationId = organizationId, Page = 1, PageSize = 25 }));
        Assert.That(ex!.Message, Is.EqualTo(message));
    }

    private static EmployeeDirectoryQueryModel DirectoryQuery(string? managerStatus = null, string? login = null, string? scope = null)
        => new()
        {
            OrganizationId = Org,
            Page = 1,
            PageSize = 100,
            ManagerStatus = managerStatus,
            LoginLinkStatus = login,
            Scope = scope,
        };

    private static EmployeeDirectoryService DirectoryService(List<Employee> employees)
        => new(Repository(employees).Object, EmployeeLoginChecksTests.Gateway([]).Object);

    private static DocumentService Documents(List<Document> documents)
    {
        var access = new Mock<IDocumentAccessService>();
        return new DocumentService(
            Repository(documents).Object,
            Repository(new List<DocumentType>()).Object,
            Repository(new List<Employee>()).Object,
            Repository(new List<EmployeeDocument>()).Object,
            access.Object,
            Microsoft.Extensions.Options.Options.Create(new ComplianceCheckOptions()),
            new FixedTimeProvider(Now));
    }
}
