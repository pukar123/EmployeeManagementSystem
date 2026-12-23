using System.Net;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Leave;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// "Who can do what": each row is user -> method and path -> expected status, run against the real
/// API with real tokens. Add a row here for every access rule a security task fixes or relies on.
/// </summary>
[TestFixture]
public sealed class WhoCanDoWhatTests : AccessTestFixture
{
    private static readonly string EmployeePortal = "/api/EmployeePortal";
    private static readonly string AdminMenuAccess = "/api/RoleKeyPermissions/ADMIN";
    private static readonly string ManagerTeamInO1 = $"/api/Manager/team?organizationId={TestSeed.O1.Id}";
    private static readonly string LeaveLedgerConsistency = "/api/LeaveLedger/consistency";

    private static readonly string MyExplanation = $"/api/LeaveBalances/me/type/{LeaveExplainerSeed.AnnualLeaveTypeId}/explanation";

    private static string EmployeeProfile(SeededEmployee employee) => $"/api/Employees/{employee.EmployeeId}/profile";

    private static string Explanation(SeededEmployee employee)
        => $"/api/LeaveBalances/employee/{employee.EmployeeId}/type/{LeaveExplainerSeed.AnnualLeaveTypeId}/explanation";

    // B19: the seven balance adjustment and run void endpoints (LeaveAdjustmentSeed access rows, all in O1).
    private static readonly string AdjustmentsOfE1 =
        $"/api/LeaveAdjustments/employee/{TestSeed.E1.EmployeeId}/type/{LeaveAdjustmentSeed.AccessAnnualLeaveTypeId}";

    private static readonly string AdjustE1 = AdjustmentsOfE1 + "/adjustment";
    private static readonly string RunsOfO1 = $"/api/LeaveOperations/runs?organizationId={TestSeed.O1.Id}&includeVoided=true";
    private static readonly string PreviewRun = $"/api/LeaveOperations/runs/{LeaveAdjustmentSeed.AccessRunId}/void-preview";
    private static readonly string VoidRun = $"/api/LeaveOperations/runs/{LeaveAdjustmentSeed.AccessRunId}/void";

    private static string OpeningOfE1(int leaveTypeId) => $"/api/LeaveAdjustments/employee/{TestSeed.E1.EmployeeId}/type/{leaveTypeId}/opening";

    private static string Reverse(long entryId) => $"/api/LeaveAdjustments/entries/{entryId}/reverse";

    private static CreateLeaveBalanceAdjustmentRequestModel OneHour => new()
    {
        Amount = 1m,
        EffectiveDate = DateOnly.FromDateTime(DateTime.UtcNow),
        Reason = "B19 access check: one hour added.",
    };

    private static ReverseLeaveLedgerEntryRequestModel ReverseBody => new() { Reason = "B19 access check: reversed." };

    private static VoidLeaveRunRequestModel VoidBody => new() { Reason = "B19 access check: run voided." };

    // B20: the compliance health check and the "Manual leave changes" audit view (read-only, full admins only).
    private static readonly string ComplianceChecksOfO1 = $"/api/Compliance/checks?organizationId={TestSeed.O1.Id}";
    private static readonly string LeaveChangesOfO1 = $"/api/Compliance/leave-changes?organizationId={TestSeed.O1.Id}";
    private static readonly string LeaveChangeOptionsOfO1 = $"/api/Compliance/leave-changes/options?organizationId={TestSeed.O1.Id}";

    /// <summary>
    /// B18: the leave roles (<see cref="LeaveAccessSeed"/>) and the explanation rows (<see cref="LeaveExplainerSeed"/>);
    /// B19: the adjustment rows (<see cref="LeaveAdjustmentSeed.AddAccessRowsAsync"/>).
    /// </summary>
    [OneTimeSetUp]
    public async Task AddLeaveRowsAsync()
    {
        await Factory.ChangeDatabaseAsync(db => LeaveAccessSeed.AddRowsAsync(db, Factory.PrivateRootPath));
        await Factory.ChangeDatabaseAsync(LeaveExplainerSeed.AddRowsAsync);
        await Factory.ChangeDatabaseAsync(LeaveAdjustmentSeed.AddAccessRowsAsync);
        await Factory.ChangeDatabaseAsync(ComplianceSeed.AddAccessRolesAsync);
    }

    private static IEnumerable<TestCaseData> StatusCases()
    {
        yield return Case("C1", TestUsers.Anonymous, HttpMethod.Get, EmployeePortal, HttpStatusCode.Unauthorized);
        yield return Case("C2", TestUsers.AdminWithUntrustedSigningKey, HttpMethod.Get, AdminMenuAccess, HttpStatusCode.Unauthorized);
        yield return Case("C3", TestUsers.Employee(TestSeed.E1), HttpMethod.Get, AdminMenuAccess, HttpStatusCode.Forbidden);
        yield return Case("C7", TestUsers.Employee(TestSeed.E1), HttpMethod.Get, EmployeeProfile(TestSeed.E2), HttpStatusCode.Forbidden);
        yield return Case("C8", TestUsers.Employee(TestSeed.E1), HttpMethod.Get, ManagerTeamInO1, HttpStatusCode.Forbidden);
        yield return Case("C9", TestUsers.Manager(TestSeed.M1), HttpMethod.Get, EmployeeProfile(TestSeed.E1), HttpStatusCode.OK);
        yield return Case("C10", TestUsers.Manager(TestSeed.M1), HttpMethod.Get, EmployeeProfile(TestSeed.E2), HttpStatusCode.Forbidden);
        yield return Case("C11", TestUsers.Manager(TestSeed.M1), HttpMethod.Get, ManagerTeamInO1, HttpStatusCode.OK);

        // B17: the leave ledger consistency check is for full admins only (AdminAccess).
        yield return Case("B17", TestUsers.Admin, HttpMethod.Get, LeaveLedgerConsistency, HttpStatusCode.OK);
        yield return Case("B17", TestUsers.Employee(TestSeed.E1), HttpMethod.Get, LeaveLedgerConsistency, HttpStatusCode.Forbidden);
        yield return Case("B17", TestUsers.Manager(TestSeed.M1), HttpMethod.Get, LeaveLedgerConsistency, HttpStatusCode.Forbidden);
        yield return Case("B17", TestUsers.Anonymous, HttpMethod.Get, LeaveLedgerConsistency, HttpStatusCode.Unauthorized);

        // B18: "Why is my balance this number?" follows the B06 View rule (self, current direct manager, leave admin).
        yield return Case("B18 I1", TestUsers.Employee(TestSeed.E1), HttpMethod.Get, Explanation(TestSeed.E1), HttpStatusCode.OK);
        yield return Case("B18 I2", TestUsers.Employee(TestSeed.E1), HttpMethod.Get, Explanation(TestSeed.E2), HttpStatusCode.Forbidden);
        yield return Case("B18 I3", TestUsers.Manager(TestSeed.M1), HttpMethod.Get, Explanation(TestSeed.E1), HttpStatusCode.OK);
        yield return Case("B18 I4", TestUsers.Manager(TestSeed.M1), HttpMethod.Get, Explanation(TestSeed.E2), HttpStatusCode.Forbidden);
        yield return Case("B18 I5", TestUsers.Unlinked(LeaveAccessSeed.LeaveOfficerRole), HttpMethod.Get, Explanation(TestSeed.E2), HttpStatusCode.OK);
        yield return Case("B18 I6", TestUsers.Admin, HttpMethod.Get, Explanation(TestSeed.E1), HttpStatusCode.OK);
        yield return Case("B18 I7", TestUsers.LinkedTo(TestSeed.E1, LeaveAccessSeed.LeaveUserRole), HttpMethod.Get, Explanation(TestSeed.E2), HttpStatusCode.Forbidden);
        yield return Case("B18 I8", TestUsers.LinkedTo(TestSeed.E1, LeaveAccessSeed.LeaveSettingsOnlyRole), HttpMethod.Get, Explanation(TestSeed.E2), HttpStatusCode.Forbidden);
        yield return Case("B18 I9", TestUsers.NoRole, HttpMethod.Get, Explanation(TestSeed.E1), HttpStatusCode.Forbidden);
        yield return Case("B18 I10", TestUsers.Anonymous, HttpMethod.Get, Explanation(TestSeed.E1), HttpStatusCode.Unauthorized);
        yield return Case("B18 I11", TestUsers.Employee(TestSeed.E1), HttpMethod.Get, MyExplanation, HttpStatusCode.OK);
        yield return Case("B18 I12", TestUsers.NoRole, HttpMethod.Get, MyExplanation, HttpStatusCode.Forbidden);
        yield return Case("B18 I13", TestUsers.Anonymous, HttpMethod.Get, MyExplanation, HttpStatusCode.Unauthorized);

        foreach (var row in B19Cases())
            yield return row;

        foreach (var row in B20Cases())
            yield return row;
    }

    /// <summary>
    /// B20 P1 to P3: the compliance checks, the audit view and its filter options are for full admins only (AdminAccess,
    /// and the services check again). A leave admin, a document admin, an attendance admin, a role granted only the new
    /// <c>compliance</c> menu (a menu grants nothing), a manager, an employee and a user with no role all get 403; no
    /// token is 401. An unknown organisation is 404 for an admin and still 403 for anyone else.
    /// </summary>
    private static IEnumerable<TestCaseData> B20Cases()
    {
        var paths = new[] { ("P1", ComplianceChecksOfO1), ("P2", LeaveChangesOfO1), ("P3", LeaveChangeOptionsOfO1) };
        var denied = new[]
        {
            ("leave admin", TestUsers.Unlinked(LeaveAccessSeed.LeaveOfficerRole)),
            ("document admin", TestUsers.Unlinked(ComplianceSeed.DocumentAdminRole)),
            ("attendance admin", TestUsers.Unlinked(ComplianceSeed.AttendanceAdminRole)),
            ("compliance menu only", TestUsers.Unlinked(ComplianceSeed.ComplianceMenuOnlyRole)),
            ("manager", TestUsers.Manager(TestSeed.M1)),
            ("employee", TestUsers.Employee(TestSeed.E1)),
            ("no role", TestUsers.NoRole),
        };

        foreach (var (id, path) in paths)
        {
            yield return Case($"B20 {id}", TestUsers.Admin, HttpMethod.Get, path, HttpStatusCode.OK);
            foreach (var (label, user) in denied)
                yield return Case($"B20 {id} {label}", user, HttpMethod.Get, path, HttpStatusCode.Forbidden);
            yield return Case($"B20 {id} anonymous", TestUsers.Anonymous, HttpMethod.Get, path, HttpStatusCode.Unauthorized);

            var unknown = path.Replace($"organizationId={TestSeed.O1.Id}", "organizationId=7999999", StringComparison.Ordinal);
            yield return Case($"B20 {id} unknown org", TestUsers.Admin, HttpMethod.Get, unknown, HttpStatusCode.NotFound);
            yield return Case($"B20 {id} unknown org employee", TestUsers.Employee(TestSeed.E1), HttpMethod.Get, unknown, HttpStatusCode.Forbidden);
        }
    }

    /// <summary>
    /// B19 P1 to P7: leave admins (unlinked) and admins may adjust (200); voiding runs is for full admins only until B33
    /// (Delivery manager decision), so a leave admin who is not an admin gets 403 on the three run endpoints. Nobody
    /// else may use any of them (403), a leave admin linked to E1 may not change E1's own balance (403), and no token is
    /// 401. Rows that succeed each use their own row (opening leave type, adjustment to reverse) so the order does not matter.
    /// </summary>
    private static IEnumerable<TestCaseData> B19Cases()
    {
        var leaveAdmin = TestUsers.Unlinked(LeaveAccessSeed.LeaveOfficerRole);
        var admin = TestUsers.Admin;
        var leaveAdminLinkedToE1 = TestUsers.LinkedTo(TestSeed.E1, LeaveAccessSeed.LeaveOfficerRole);
        var denied = new[]
        {
            TestUsers.Employee(TestSeed.E1),
            TestUsers.Manager(TestSeed.M1),
            TestUsers.LinkedTo(TestSeed.E2, LeaveAccessSeed.LeaveUserRole),
            TestUsers.LinkedTo(TestSeed.E2, LeaveAccessSeed.LeaveSettingsOnlyRole),
            TestUsers.LinkedTo(TestSeed.E2, LeaveAccessSeed.LeaveOverviewOnlyRole),
            TestUsers.NoRole,
        };
        var openingA = OpeningOfE1(LeaveAdjustmentSeed.AccessOpeningLeaveTypeA);
        var openingB = OpeningOfE1(LeaveAdjustmentSeed.AccessOpeningLeaveTypeB);
        var reverseDenied = Reverse(LeaveAdjustmentSeed.AccessAdjustmentDenied);

        // P1 list adjustments, P2 opening, P3 adjustment, P4 reverse.
        yield return Case("B19 P1", leaveAdmin, HttpMethod.Get, AdjustmentsOfE1, HttpStatusCode.OK);
        yield return Case("B19 P1", admin, HttpMethod.Get, AdjustmentsOfE1, HttpStatusCode.OK);
        yield return Case("B19 P2", leaveAdmin, HttpMethod.Post, openingA, HttpStatusCode.OK, OneHour);
        yield return Case("B19 P2", admin, HttpMethod.Post, openingB, HttpStatusCode.OK, OneHour);
        yield return Case("B19 P3", leaveAdmin, HttpMethod.Post, AdjustE1, HttpStatusCode.OK, OneHour);
        yield return Case("B19 P3", admin, HttpMethod.Post, AdjustE1, HttpStatusCode.OK, OneHour);
        yield return Case("B19 P4", leaveAdmin, HttpMethod.Post, Reverse(LeaveAdjustmentSeed.AccessAdjustmentForLeaveAdmin), HttpStatusCode.OK, ReverseBody);
        yield return Case("B19 P4", admin, HttpMethod.Post, Reverse(LeaveAdjustmentSeed.AccessAdjustmentForAdmin), HttpStatusCode.OK, ReverseBody);

        // Own balance (AC 48).
        yield return Case("B19 P2 own", leaveAdminLinkedToE1, HttpMethod.Post, openingA, HttpStatusCode.Forbidden, OneHour);
        yield return Case("B19 P3 own", leaveAdminLinkedToE1, HttpMethod.Post, AdjustE1, HttpStatusCode.Forbidden, OneHour);
        yield return Case("B19 P4 own", leaveAdminLinkedToE1, HttpMethod.Post, reverseDenied, HttpStatusCode.Forbidden, ReverseBody);

        // P5 list runs, P6 void preview, P7 void: full admins only (Delivery manager decision).
        yield return Case("B19 P5", admin, HttpMethod.Get, RunsOfO1, HttpStatusCode.OK);
        yield return Case("B19 P6", admin, HttpMethod.Get, PreviewRun, HttpStatusCode.OK);
        yield return Case("B19 P7", admin, HttpMethod.Post, VoidRun, HttpStatusCode.OK, VoidBody);
        yield return Case("B19 P5 leave admin", leaveAdmin, HttpMethod.Get, RunsOfO1, HttpStatusCode.Forbidden);
        yield return Case("B19 P6 leave admin", leaveAdmin, HttpMethod.Get, PreviewRun, HttpStatusCode.Forbidden);
        yield return Case("B19 P7 leave admin", leaveAdmin, HttpMethod.Post, VoidRun, HttpStatusCode.Forbidden, VoidBody);

        var number = 0;
        foreach (var user in denied)
        {
            number++;
            yield return Case($"B19 D{number} P1", user, HttpMethod.Get, AdjustmentsOfE1, HttpStatusCode.Forbidden);
            yield return Case($"B19 D{number} P2", user, HttpMethod.Post, openingA, HttpStatusCode.Forbidden, OneHour);
            yield return Case($"B19 D{number} P3", user, HttpMethod.Post, AdjustE1, HttpStatusCode.Forbidden, OneHour);
            yield return Case($"B19 D{number} P4", user, HttpMethod.Post, reverseDenied, HttpStatusCode.Forbidden, ReverseBody);
            yield return Case($"B19 D{number} P5", user, HttpMethod.Get, RunsOfO1, HttpStatusCode.Forbidden);
            yield return Case($"B19 D{number} P6", user, HttpMethod.Get, PreviewRun, HttpStatusCode.Forbidden);
            yield return Case($"B19 D{number} P7", user, HttpMethod.Post, VoidRun, HttpStatusCode.Forbidden, VoidBody);
        }

        var anonymous = TestUsers.Anonymous;
        yield return Case("B19 A P1", anonymous, HttpMethod.Get, AdjustmentsOfE1, HttpStatusCode.Unauthorized);
        yield return Case("B19 A P2", anonymous, HttpMethod.Post, openingA, HttpStatusCode.Unauthorized, OneHour);
        yield return Case("B19 A P3", anonymous, HttpMethod.Post, AdjustE1, HttpStatusCode.Unauthorized, OneHour);
        yield return Case("B19 A P4", anonymous, HttpMethod.Post, reverseDenied, HttpStatusCode.Unauthorized, ReverseBody);
        yield return Case("B19 A P5", anonymous, HttpMethod.Get, RunsOfO1, HttpStatusCode.Unauthorized);
        yield return Case("B19 A P6", anonymous, HttpMethod.Get, PreviewRun, HttpStatusCode.Unauthorized);
        yield return Case("B19 A P7", anonymous, HttpMethod.Post, VoidRun, HttpStatusCode.Unauthorized, VoidBody);

        // AC 50: no access and an id that does not exist is 403, never 404; with access it is 404.
        yield return Case("B19 N1", TestUsers.Employee(TestSeed.E1), HttpMethod.Post, Reverse(7_999_999), HttpStatusCode.Forbidden, ReverseBody);
        yield return Case("B19 N2", leaveAdmin, HttpMethod.Post, Reverse(7_999_999), HttpStatusCode.NotFound, ReverseBody);
        yield return Case("B19 N3", TestUsers.NoRole, HttpMethod.Get, "/api/LeaveOperations/runs/7999999/void-preview", HttpStatusCode.Forbidden);
        yield return Case("B19 N4", admin, HttpMethod.Get, "/api/LeaveOperations/runs/7999999/void-preview", HttpStatusCode.NotFound);
    }

    [TestCaseSource(nameof(StatusCases))]
    public async Task Request_ReturnsExpectedStatus(
        TestUser user, HttpMethod method, string path, HttpStatusCode expected, object? body)
    {
        await ExpectStatusAsync(user, method, path, expected, body);
    }

    [Test]
    public async Task C4_AdminReadsAdminMenuAccess_ReturnsSeededAdminMenus()
    {
        var user = TestUsers.Admin;
        var body = await ExpectStatusAsync(user, HttpMethod.Get, AdminMenuAccess, HttpStatusCode.OK);
        var json = ParseJson(body, user, HttpMethod.Get, AdminMenuAccess);

        Assert.Multiple(() =>
        {
            Assert.That(
                json.TryGetProperty("roleKey", out var roleKey) ? roleKey.GetString() : null,
                Is.EqualTo(TestSeed.AdminRoleKey),
                BodyMessage(user, HttpMethod.Get, AdminMenuAccess, "roleKey", TestSeed.AdminRoleKey, body));
            Assert.That(
                json.TryGetProperty("menuIds", out var menuIds) && menuIds.ValueKind == JsonValueKind.Array
                    ? menuIds.GetArrayLength()
                    : 0,
                Is.GreaterThan(0),
                BodyMessage(user, HttpMethod.Get, AdminMenuAccess, "menuIds", "to be a non-empty list", body));
        });
    }

    [Test]
    public async Task C5_LinkedEmployeeOpensPortal_SeesOwnProfile()
    {
        var user = TestUsers.Employee(TestSeed.E1);
        var body = await ExpectStatusAsync(user, HttpMethod.Get, EmployeePortal, HttpStatusCode.OK);
        var json = ParseJson(body, user, HttpMethod.Get, EmployeePortal);

        Assert.Multiple(() =>
        {
            Assert.That(
                json.TryGetProperty("hasLinkedEmployeeProfile", out var linked) && linked.ValueKind == JsonValueKind.True,
                Is.True,
                BodyMessage(user, HttpMethod.Get, EmployeePortal, "hasLinkedEmployeeProfile", "true", body));
            Assert.That(
                json.TryGetProperty("employeeId", out var employeeId) && employeeId.ValueKind == JsonValueKind.Number
                    ? employeeId.GetInt32()
                    : (int?)null,
                Is.EqualTo(TestSeed.E1.EmployeeId),
                BodyMessage(user, HttpMethod.Get, EmployeePortal, "employeeId", $"{TestSeed.E1.EmployeeId} (E1)", body));
        });
    }

    [Test]
    public async Task C6_UnlinkedUserOpensPortal_SeesNoProfile()
    {
        var user = TestUsers.NoRole;
        var body = await ExpectStatusAsync(user, HttpMethod.Get, EmployeePortal, HttpStatusCode.OK);
        var json = ParseJson(body, user, HttpMethod.Get, EmployeePortal);

        Assert.Multiple(() =>
        {
            Assert.That(
                json.TryGetProperty("hasLinkedEmployeeProfile", out var linked) && linked.ValueKind == JsonValueKind.False,
                Is.True,
                BodyMessage(user, HttpMethod.Get, EmployeePortal, "hasLinkedEmployeeProfile", "false", body));
            Assert.That(
                !json.TryGetProperty("employeeId", out var employeeId) || employeeId.ValueKind == JsonValueKind.Null,
                Is.True,
                BodyMessage(user, HttpMethod.Get, EmployeePortal, "employeeId", "to be missing or null", body));
        });
    }
}
