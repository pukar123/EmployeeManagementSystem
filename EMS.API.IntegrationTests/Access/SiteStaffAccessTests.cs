using System.Net;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B29: <c>GET api/Sites/{siteId}/employees</c> returns the full employee record (date of birth, phone, email, archive
/// reason), so only callers who may view employees get it: admins (ADMIN or ADMINISTRATOR) and roles with
/// <c>employees.view</c> or a capability that implies it. Everyone else signed in gets a bare 403, before the site is
/// looked up, so a missing or deleted site is 403 for them too. Allowed callers get exactly what they got before B29:
/// every linked employee (archived ones included), all fields, ordered by last name and then first name, and a 404
/// for a missing or deleted site. Sites have no organisation, so S-O2 (staff in O2) is still listed in full (N3: B33).
/// This fixture has its own database (<see cref="SiteStaffSeed"/> rows).
/// </summary>
[TestFixture]
public sealed class SiteStaffAccessTests : AccessTestFixture
{
    private static readonly string SiteO1 = StaffOf(SiteStaffSeed.SiteO1Id);
    private static readonly string SiteO2 = StaffOf(SiteStaffSeed.SiteO2Id);
    private static readonly string SiteMissing = StaffOf(SiteStaffSeed.MissingSiteId);
    private static readonly string SiteDeleted = StaffOf(SiteStaffSeed.SiteDeletedId);

    // Ordered by last name, then first name: "Archived" (A1) before "Report" (E1).
    private static readonly int[] SiteO1Staff = [SiteStaffSeed.A1.EmployeeId, TestSeed.E1.EmployeeId];
    private static readonly int[] SiteO2Staff = [SiteStaffSeed.Z1.EmployeeId];

    private static string StaffOf(int siteId) => $"/api/Sites/{siteId}/employees";

    [OneTimeSetUp]
    public async Task AddSiteStaffRowsAsync()
    {
        await Factory.ChangeDatabaseAsync(SiteStaffSeed.AddRowsAsync);
    }

    private static IEnumerable<TestCaseData> RefusedAndMissingCases()
    {
        var employee = TestUsers.Employee(TestSeed.E1);
        var manager = TestUsers.Manager(TestSeed.M1);
        var noRole = TestUsers.NoRole;
        var viewer = TestUsers.LinkedTo(TestSeed.E2, SiteStaffSeed.ViewerRole);
        var admin = TestUsers.Admin;

        // A plain employee, even for the site they work at (E1 is linked to S-O1).
        yield return Case("B29-01", employee, HttpMethod.Get, SiteO1, HttpStatusCode.Forbidden);
        yield return Case("B29-02", employee, HttpMethod.Get, SiteO2, HttpStatusCode.Forbidden);
        yield return Case("B29-03", employee, HttpMethod.Get, SiteMissing, HttpStatusCode.Forbidden);

        // A manager without employees.view, even where a direct report (E1) works.
        yield return Case("B29-04", manager, HttpMethod.Get, SiteO1, HttpStatusCode.Forbidden);
        yield return Case("B29-05", manager, HttpMethod.Get, SiteO2, HttpStatusCode.Forbidden);
        yield return Case("B29-06", manager, HttpMethod.Get, SiteMissing, HttpStatusCode.Forbidden);

        // Signed in, no role, no link.
        yield return Case("B29-07", noRole, HttpMethod.Get, SiteO1, HttpStatusCode.Forbidden);
        yield return Case("B29-08", noRole, HttpMethod.Get, SiteO2, HttpStatusCode.Forbidden);
        yield return Case("B29-09", noRole, HttpMethod.Get, SiteMissing, HttpStatusCode.Forbidden);

        // Callers with view rights still get 404 for a missing site.
        yield return Case("B29-12", viewer, HttpMethod.Get, SiteMissing, HttpStatusCode.NotFound);
        yield return Case("B29-17", admin, HttpMethod.Get, SiteMissing, HttpStatusCode.NotFound);

        // No token.
        yield return Case("B29-18", TestUsers.Anonymous, HttpMethod.Get, SiteO1, HttpStatusCode.Unauthorized);

        // A soft-deleted site (E1 is linked to it): 403 without view rights, 404 with them.
        yield return Case("B29-19", employee, HttpMethod.Get, SiteDeleted, HttpStatusCode.Forbidden);
        yield return Case("B29-20", viewer, HttpMethod.Get, SiteDeleted, HttpStatusCode.NotFound);
        yield return Case("B29-21", admin, HttpMethod.Get, SiteDeleted, HttpStatusCode.NotFound);
    }

    [TestCaseSource(nameof(RefusedAndMissingCases))]
    public async Task Request_ReturnsExpectedStatus(
        TestUser user, HttpMethod method, string path, HttpStatusCode expected, object? body)
    {
        var responseBody = await ExpectStatusAsync(user, method, path, expected, body);

        if (expected == HttpStatusCode.Forbidden)
        {
            Assert.That(responseBody, Is.Empty,
                BodyMessage(user, method, path, "the 403 body", "to be empty (no employee data)", responseBody));
        }
    }

    private static IEnumerable<TestCaseData> AllowedCases()
    {
        var viewer = TestUsers.LinkedTo(TestSeed.E2, SiteStaffSeed.ViewerRole);
        var admin = TestUsers.Admin;

        yield return Allowed("B29-10", viewer, SiteO1, SiteO1Staff);
        yield return Allowed("B29-11", viewer, SiteO2, SiteO2Staff);
        yield return Allowed("B29-13", TestUsers.Unlinked(SiteStaffSeed.ViewerRole), SiteO1, SiteO1Staff);
        yield return Allowed("B29-14", TestUsers.Unlinked(SiteStaffSeed.ManageOnlyRole), SiteO1, SiteO1Staff);
        yield return Allowed("B29-15", admin, SiteO1, SiteO1Staff);
        yield return Allowed("B29-16", admin, SiteO2, SiteO2Staff);
        yield return Allowed("B29-22", TestUsers.Unlinked("Administrator"), SiteO1, SiteO1Staff);
        yield return Allowed("B29-23", TestUsers.Unlinked(SiteStaffSeed.AccessOnlyRole), SiteO1, SiteO1Staff);
        yield return Allowed("B29-24", TestUsers.Unlinked(SiteStaffSeed.ExportOnlyRole), SiteO1, SiteO1Staff);
    }

    private static TestCaseData Allowed(string id, TestUser user, string path, int[] expectedIds)
        => new TestCaseData(user, path, expectedIds)
            .SetName($"{id} {user.Description.Replace("(", string.Empty).Replace(")", string.Empty)} GET {path.Replace("/", "_")} returns 200 with the full list");

    [TestCaseSource(nameof(AllowedCases))]
    public async Task AllowedCaller_GetsTheFullListAsBefore(TestUser user, string path, int[] expectedIds)
    {
        var body = await ExpectStatusAsync(user, HttpMethod.Get, path, HttpStatusCode.OK);
        var json = ParseJson(body, user, HttpMethod.Get, path);

        Assert.That(json.ValueKind, Is.EqualTo(JsonValueKind.Array),
            BodyMessage(user, HttpMethod.Get, path, "the body", "to be a JSON array", body));

        var items = json.EnumerateArray().ToList();
        var ids = items.Select(item => item.GetProperty("id").GetInt32()).ToList();

        Assert.That(ids, Is.EqualTo(expectedIds),
            BodyMessage(user, HttpMethod.Get, path, "the employee ids, in order,", $"[{string.Join(", ", expectedIds)}]", body));

        Assert.Multiple(() =>
        {
            foreach (var item in items)
            {
                // N2: authorised callers keep every field of the full record.
                foreach (var field in new[] { "email", "phoneNumber", "dateOfBirth", "organizationId", "archiveReason", "retentionUntilUtc" })
                {
                    Assert.That(item.TryGetProperty(field, out _), Is.True,
                        BodyMessage(user, HttpMethod.Get, path, $"field {field}", "on every item", body));
                }
            }

            if (ids.Contains(SiteStaffSeed.A1.EmployeeId))
            {
                var archived = items.Single(item => item.GetProperty("id").GetInt32() == SiteStaffSeed.A1.EmployeeId);
                Assert.That(archived.GetProperty("isArchived").GetBoolean(), Is.True,
                    BodyMessage(user, HttpMethod.Get, path, "A1", "to be listed as archived", body));
                Assert.That(archived.GetProperty("archiveReason").GetString(), Is.EqualTo(SiteStaffSeed.ArchiveReason),
                    BodyMessage(user, HttpMethod.Get, path, "A1's archive reason", "to be returned as before", body));
            }

            if (ids.Contains(SiteStaffSeed.Z1.EmployeeId))
            {
                var other = items.Single(item => item.GetProperty("id").GetInt32() == SiteStaffSeed.Z1.EmployeeId);
                Assert.That(other.GetProperty("organizationId").GetInt32(), Is.EqualTo(SiteStaffSeed.OrganizationO2),
                    BodyMessage(user, HttpMethod.Get, path, "Z1", "to be in O2", body));
            }
        });
    }
}
