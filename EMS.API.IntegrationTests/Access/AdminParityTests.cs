using System.Net;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.Services.Employees;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B30 parity matrix (section 5.2, AC-4 to AC-12, AC-22 and AC-23): one definition of "admin". For every row the four
/// admin personas (A = role <c>Admin</c>, A2 = <c>ADMINISTRATOR</c>, A2t = <c>Administrator</c>, A2l =
/// <c>administrator</c>) get the identical status code, never 401 or 403, and for read rows the identical item count.
/// The non-admin personas (employee, manager, an HR user with all four <c>employees.*</c> capabilities, the leave,
/// attendance and document admins, a user with no role) get 403 and no token gets 401, as before B30, on every row
/// protected by an admin-only policy. Leave, attendance and document admins keep their own area.
/// <para>
/// Writes never change shared rows in a way that changes another persona's answer: creates use a new name per persona,
/// changes of seeded rows use one row per persona, and the rest use an id that does not exist (the same 404 for every
/// admin, and 403 for everyone else because the policy runs first).
/// </para>
/// </summary>
[TestFixture]
public sealed class AdminParityTests : AccessTestFixture
{
    private const string HrAllFourRole = "B30HrAllFour";
    private const int MissingId = 7_999_999;

    /// <summary>E2's tasks: one per admin persona (index 0 to 3) and one for the non-admin rows (index 10).</summary>
    private const int E2TaskBaseId = 30_000;

    private static readonly int O1 = TestSeed.O1.Id;

    private static readonly string AdjustmentsOfE1 =
        $"/api/LeaveAdjustments/employee/{TestSeed.E1.EmployeeId}/type/{LeaveAdjustmentSeed.AccessAnnualLeaveTypeId}";

    private static readonly string RunsOfO1 = $"/api/LeaveOperations/runs?organizationId={O1}&includeVoided=true";
    private static readonly string PreviewRun = $"/api/LeaveOperations/runs/{LeaveAdjustmentSeed.AccessRunId}/void-preview";

    /// <summary>One row of the matrix. <c>{task}</c> in the path is replaced by the persona's own E2 task id.</summary>
    public sealed record Row(
        string Id,
        HttpMethod Method,
        string Path,
        Func<int, object?>? Body = null,
        bool CompareCount = false,
        HttpStatusCode? NonAdminStatus = HttpStatusCode.Forbidden,
        string[]? AreaAdmins = null)
    {
        public string PathFor(int persona) => Path.Replace("{task}", (E2TaskBaseId + persona).ToString(), StringComparison.Ordinal);

        public object? BodyFor(int persona) => Body?.Invoke(persona);
    }

    [OneTimeSetUp]
    public async Task AddRowsAsync()
    {
        await Factory.ChangeDatabaseAsync(db => LeaveAccessSeed.AddRowsAsync(db, Factory.PrivateRootPath));
        await Factory.ChangeDatabaseAsync(LeaveExplainerSeed.AddRowsAsync);
        await Factory.ChangeDatabaseAsync(LeaveAdjustmentSeed.AddAccessRowsAsync);
        await Factory.ChangeDatabaseAsync(ComplianceSeed.AddAccessRolesAsync);
        await Factory.ChangeDatabaseAsync(db =>
        {
            // HR: all four employees.* capabilities, no menus. Not an admin (B28 N3), so it must not pass admin checks.
            foreach (var capability in new[] { EmployeeCapabilities.View, EmployeeCapabilities.Manage, EmployeeCapabilities.Access, EmployeeCapabilities.Export })
                db.RoleKeyCapabilities.Add(new RoleKeyCapability { RoleKey = HrAllFourRole.ToUpperInvariant(), CapabilityKey = capability, Allowed = true });

            var now = DateTime.UtcNow;
            foreach (var persona in new[] { 0, 1, 2, 3, 10 })
            {
                db.TaskItems.Add(new TaskItem
                {
                    Id = E2TaskBaseId + persona,
                    EmployeeId = TestSeed.E2.EmployeeId,
                    OrganizationId = O1,
                    Title = $"B30 task of E2 ({persona})",
                    Status = TaskWorkflowStatus.Assigned,
                    AssignedAtUtc = now,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                });
            }

            return Task.CompletedTask;
        });
    }

    private static IReadOnlyList<TestUser> Admins() =>
    [
        TestUsers.Admin,
        TestUsers.Unlinked("ADMINISTRATOR"),
        TestUsers.Unlinked("Administrator"),
        TestUsers.Unlinked("administrator"),
    ];

    private static IReadOnlyList<(string Label, TestUser User)> NonAdmins() =>
    [
        ("E", TestUsers.Employee(TestSeed.E1)),
        ("M", TestUsers.Manager(TestSeed.M1)),
        ("HR", TestUsers.Unlinked(HrAllFourRole)),
        ("LA", TestUsers.Unlinked(LeaveAccessSeed.LeaveOfficerRole)),
        ("ATA", TestUsers.Unlinked(ComplianceSeed.AttendanceAdminRole)),
        ("DA", TestUsers.Unlinked(ComplianceSeed.DocumentAdminRole)),
        ("N", TestUsers.NoRole),
    ];

    private static DateTime Day(int offset) => DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(offset), DateTimeKind.Utc);

    private static IEnumerable<Row> Rows()
    {
        var noItems = Array.Empty<object>();

        // Shifts, tasks and onboarding templates: [Authorize(Roles = Admin)] before B30 (BC-1 to BC-3).
        yield return new Row("P01 shifts list", HttpMethod.Get, $"/api/Shifts?organizationId={O1}", CompareCount: true);
        yield return new Row("P02 shifts create", HttpMethod.Post, "/api/Shifts", i => new
        {
            organizationId = O1,
            employeeId = TestSeed.E1.EmployeeId,
            title = $"B30 shift {i}",
            startAtUtc = Day(40 + i).AddHours(9),
            endAtUtc = Day(40 + i).AddHours(17),
        });
        yield return new Row("P03 shifts delete", HttpMethod.Delete, $"/api/Shifts/{MissingId}");
        yield return new Row("P04 tasks create", HttpMethod.Post, "/api/Tasks", i => new
        {
            employeeId = TestSeed.E2.EmployeeId,
            organizationId = O1,
            title = $"B30 created task {i}",
        });
        yield return new Row("P05 tasks update", HttpMethod.Put, $"/api/Tasks/{MissingId}", i => new
        {
            employeeId = TestSeed.E2.EmployeeId,
            organizationId = O1,
            title = $"B30 changed task {i}",
        });
        yield return new Row("P06 tasks delete", HttpMethod.Delete, $"/api/Tasks/{MissingId}");
        yield return new Row("P07 onboarding template create", HttpMethod.Post, "/api/onboarding/templates", i => new
        {
            organizationId = O1,
            name = $"B30 template {i}",
            isActive = true,
            isDefault = false,
            items = noItems,
        });
        yield return new Row("P08 onboarding template update", HttpMethod.Put, $"/api/onboarding/templates/{MissingId}", i => new
        {
            organizationId = O1,
            name = $"B30 template changed {i}",
            isActive = true,
            isDefault = false,
            items = noItems,
        });
        yield return new Row("P09 onboarding template delete", HttpMethod.Delete, $"/api/onboarding/templates/{MissingId}");

        // User Management in-process: [Authorize(Roles = Admin)] before B30 (BC-4).
        yield return new Row("P10 UM users list", HttpMethod.Get, "/api/Users", CompareCount: true);
        yield return new Row("P11 UM set user roles", HttpMethod.Put, $"/api/Users/{MissingId}/roles", _ => new { roleIds = Array.Empty<int>() });
        yield return new Row("P12 UM set password", HttpMethod.Post, $"/api/Users/{MissingId}/password", _ => new { newPassword = "B30-Correct-Horse-42!" });
        yield return new Row("P13 UM role metadata", HttpMethod.Get, "/api/Roles/metadata/v1", CompareCount: true);
        yield return new Row("P14 UM create role", HttpMethod.Post, "/api/Roles", i => new { name = $"B30PARITY{i}" });

        // AdminAccess (BC-5), including the compliance page and the manual-changes list (BL-3).
        yield return new Row("P15 admin menus", HttpMethod.Get, "/api/RoleKeyPermissions/ADMIN", CompareCount: true);
        yield return new Row("P16 set role capabilities", HttpMethod.Put, "/api/RoleKeyCapabilities/B30PARITY", _ => new { capabilityKeys = Array.Empty<string>() });
        yield return new Row("P17 cutover readiness", HttpMethod.Get, "/api/authorization-cutover/readiness");
        yield return new Row("P18 authorisation telemetry", HttpMethod.Get, "/api/AuthorizationTelemetry");
        yield return new Row("P19 compliance checks", HttpMethod.Get, $"/api/Compliance/checks?organizationId={O1}", CompareCount: true);
        yield return new Row("P20 manual leave changes", HttpMethod.Get, $"/api/Compliance/leave-changes?organizationId={O1}", CompareCount: true);
        yield return new Row("P21 manual leave change options", HttpMethod.Get, $"/api/Compliance/leave-changes/options?organizationId={O1}");
        yield return new Row("P22 leave ledger consistency", HttpMethod.Get, "/api/LeaveLedger/consistency");
        yield return new Row("P23 leave runs", HttpMethod.Get, RunsOfO1, CompareCount: true);
        yield return new Row("P24 leave run void preview", HttpMethod.Get, PreviewRun);
        yield return new Row("P25 void a missing run", HttpMethod.Post, $"/api/LeaveOperations/runs/{MissingId}/void", _ => new { reason = "B30 parity check." });

        // RoleAdmin, OrganizationAdmin and MenuAdmin (BC-6).
        yield return new Row("P26 job position roles", HttpMethod.Put, $"/api/JobPositions/{MissingId}/roles", _ => new { roleKeys = Array.Empty<string>() });
        yield return new Row("P27 department create", HttpMethod.Post, "/api/Departments", i => new { organizationId = O1, name = $"B30 Department {i}" });
        yield return new Row("P28 site update", HttpMethod.Put, $"/api/Sites/{MissingId}", i => new { organizationId = O1, name = $"B30 Site {i}" });
        yield return new Row("P29 organisation create", HttpMethod.Post, "/api/Organizations", i => new { name = $"B30 Organisation {i}" });
        yield return new Row("P30 menu create", HttpMethod.Post, "/api/Menus", i => new
        {
            key = $"b30.parity{i}",
            label = $"B30 parity {i}",
            routePath = $"/b30-parity-{i}",
            sortOrder = 990 + i,
        });

        // Area admin policies: the matching area admin keeps access; everybody else who is not an admin gets 403.
        yield return new Row("P31 leave type create", HttpMethod.Post, "/api/LeaveTypes", i => new
        {
            organizationId = O1,
            name = $"B30 Leave {i}",
            isActive = true,
        }, AreaAdmins: ["LA"]);
        yield return new Row("P32 leave adjustments list", HttpMethod.Get, AdjustmentsOfE1, CompareCount: true, AreaAdmins: ["LA"]);
        yield return new Row("P33 manual attendance", HttpMethod.Post, "/api/Attendance/manual-entry", i => new
        {
            organizationId = O1,
            employeeId = TestSeed.E2.EmployeeId,
            workDate = Day(-20 - i),
            checkInAtUtc = Day(-20 - i).AddHours(9),
            checkOutAtUtc = Day(-20 - i).AddHours(17),
            manualReason = "B30 parity check",
        }, AreaAdmins: ["ATA"]);
        yield return new Row("P34 document update", HttpMethod.Put, $"/api/Documents/{MissingId}", _ => new { documentTypeId = 1 }, AreaAdmins: ["DA"]);

        // Service-level admin bypass (the answer for a non-admin depends on their own data, so only admins are compared).
        yield return new Row("P35 all documents", HttpMethod.Get, "/api/Documents", CompareCount: true, NonAdminStatus: null);
        yield return new Row("P36 employee access me", HttpMethod.Get, "/api/employee-access/me", NonAdminStatus: HttpStatusCode.OK);
        yield return new Row("P37 employee profile", HttpMethod.Get, $"/api/Employees/{TestSeed.E2.EmployeeId}/profile", NonAdminStatus: null);
        yield return new Row("P38 employee export", HttpMethod.Get, $"/api/Employees/export?organizationId={O1}", NonAdminStatus: null);
        yield return new Row("P39 manager team of M1", HttpMethod.Get, $"/api/Manager/team?organizationId={O1}&managerId={TestSeed.M1.EmployeeId}", NonAdminStatus: null);
        yield return new Row("P40 navigation menus", HttpMethod.Get, "/api/Navigation/menus", CompareCount: true, NonAdminStatus: null);

        // Tasks: IsInRole before B30, so only the exact name "Admin" saw every task (BC-2).
        yield return new Row("P41 tasks list", HttpMethod.Get, "/api/Tasks", CompareCount: true, NonAdminStatus: null);
        yield return new Row("P42 tasks of E2", HttpMethod.Get, $"/api/Tasks?employeeId={TestSeed.E2.EmployeeId}", CompareCount: true, NonAdminStatus: null);
        yield return new Row("P43 task of E2", HttpMethod.Get, "/api/Tasks/{task}");
        yield return new Row("P44 task status of E2", HttpMethod.Patch, "/api/Tasks/{task}/status", _ => new { status = (int)TaskWorkflowStatus.InProgress });
    }

    private static IEnumerable<TestCaseData> AdminRows()
        => Rows().Select(row => new TestCaseData(row).SetName($"B30 {row.Id} admins get identical results"));

    private static IEnumerable<TestCaseData> NonAdminRows()
        => Rows().Where(row => row.NonAdminStatus is not null)
            .Select(row => new TestCaseData(row).SetName($"B30 {row.Id} non-admins unchanged"));

    /// <summary>AC-4, AC-6 to AC-10, AC-12 and AC-22: the four admin names get the same answer, never 401 or 403.</summary>
    [TestCaseSource(nameof(AdminRows))]
    public async Task Admins_GetIdenticalResults(Row row)
    {
        var admins = Admins();
        var results = new List<(string Who, string Path, HttpStatusCode Status, int? Count, string Body)>();
        for (var i = 0; i < admins.Count; i++)
        {
            var path = row.PathFor(i);
            var (status, body) = await SendCaseAsync(admins[i], row.Method, path, row.BodyFor(i));
            results.Add((admins[i].Description, path, status, row.CompareCount ? CountOf(body) : null, body));
        }

        var first = results[0];
        Assert.Multiple(() =>
        {
            Assert.That((int)first.Status, Is.Not.EqualTo(401).And.Not.EqualTo(403).And.LessThan(500), Describe(first));
            foreach (var other in results.Skip(1))
            {
                Assert.That(other.Status, Is.EqualTo(first.Status), $"{Describe(other)} (A got {(int)first.Status})");
                if (row.CompareCount)
                    Assert.That(other.Count, Is.EqualTo(first.Count), $"{Describe(other)}: item count (A got {first.Count})");
            }
        });
    }

    /// <summary>AC-5, AC-6, AC-9 and AC-23: no one who is not an admin gains anything.</summary>
    [TestCaseSource(nameof(NonAdminRows))]
    public async Task NonAdmins_GetThePreB30Status(Row row)
    {
        var nonAdmins = NonAdmins();
        var results = new List<(string Who, string Path, HttpStatusCode Status, HttpStatusCode Expected, string Body)>();
        for (var j = 0; j < nonAdmins.Count; j++)
        {
            var (label, user) = nonAdmins[j];
            if (row.AreaAdmins?.Contains(label) == true)
                continue;

            var path = row.PathFor(10);
            var (status, body) = await SendCaseAsync(user, row.Method, path, row.BodyFor(100 + j));
            results.Add((user.Description, path, status, row.NonAdminStatus!.Value, body));
        }

        var anonymousPath = row.PathFor(10);
        var anonymous = await SendCaseAsync(TestUsers.Anonymous, row.Method, anonymousPath, row.BodyFor(200));
        results.Add((TestUsers.Anonymous.Description, anonymousPath, anonymous.Status, HttpStatusCode.Unauthorized, anonymous.Body));

        Assert.Multiple(() =>
        {
            foreach (var result in results)
            {
                Assert.That(
                    result.Status,
                    Is.EqualTo(result.Expected),
                    $"{result.Who} -> {row.Method} {result.Path}: expected {(int)result.Expected}, got {(int)result.Status}. Body starts: {Preview(result.Body)}");
            }
        });
    }

    /// <summary>AC-12 and FR-6a: every admin name gets all four capabilities and isAdmin; HR with all four does not.</summary>
    [Test]
    public async Task EmployeeAccessMe_IsAdmin_FollowsTheSharedRule()
    {
        const string path = "/api/employee-access/me";

        foreach (var admin in Admins())
        {
            var json = ParseJson(await ExpectStatusAsync(admin, HttpMethod.Get, path, HttpStatusCode.OK), admin, HttpMethod.Get, path);
            Assert.Multiple(() =>
            {
                foreach (var field in new[] { "view", "manage", "access", "export", "isAdmin" })
                    Assert.That(json.GetProperty(field).GetBoolean(), Is.True, $"{admin.Description}: {field}");
            });
        }

        foreach (var (label, user) in NonAdmins())
        {
            var json = ParseJson(await ExpectStatusAsync(user, HttpMethod.Get, path, HttpStatusCode.OK), user, HttpMethod.Get, path);
            Assert.That(json.GetProperty("isAdmin").GetBoolean(), Is.False, $"{label} ({user.Description}) is not an admin");
            if (label == "HR")
                Assert.That(json.GetProperty("manage").GetBoolean(), Is.True, "HR holds the employees.* capabilities");
        }
    }

    /// <summary>AC-12: every admin name may pick any manager on the team dashboard.</summary>
    [Test]
    public async Task ManagerTeam_EveryAdminName_AllowsManagerSelection()
    {
        var path = $"/api/Manager/team?organizationId={O1}&managerId={TestSeed.M1.EmployeeId}";
        foreach (var admin in Admins())
        {
            var json = ParseJson(await ExpectStatusAsync(admin, HttpMethod.Get, path, HttpStatusCode.OK), admin, HttpMethod.Get, path);
            Assert.That(json.GetProperty("allowsManagerSelection").GetBoolean(), Is.True, admin.Description);
        }
    }

    /// <summary>AC-8: every admin name sees E2's tasks (not "own tasks only"), the same list as A.</summary>
    [Test]
    public async Task TasksOfAnotherEmployee_EveryAdminName_SeesThem()
    {
        var path = $"/api/Tasks?employeeId={TestSeed.E2.EmployeeId}";
        foreach (var admin in Admins())
        {
            var body = await ExpectStatusAsync(admin, HttpMethod.Get, path, HttpStatusCode.OK);
            Assert.That(CountOf(body), Is.GreaterThanOrEqualTo(5), $"{admin.Description} sees the seeded tasks of E2");
        }
    }

    /// <summary>The number of items in a list response (an array, or an object's items, menuIds or checks array).</summary>
    private static int? CountOf(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
                return root.GetArrayLength();

            if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (var name in new[] { "items", "menuIds", "checks", "entries" })
                {
                    if (root.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array)
                        return list.GetArrayLength();
                }
            }
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static string Describe((string Who, string Path, HttpStatusCode Status, int? Count, string Body) result)
        => $"{result.Who} -> {result.Path}: got {(int)result.Status}. Body starts: {Preview(result.Body)}";

    private static string Preview(string body)
        => string.IsNullOrEmpty(body) ? "(empty)" : body.Length <= 300 ? body : body[..300] + "...";
}
