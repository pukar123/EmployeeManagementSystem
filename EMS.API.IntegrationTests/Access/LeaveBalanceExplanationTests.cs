using System.Net;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B18: the "Why is my balance this number?" endpoints against the real API with real tokens. The fixture has its own
/// database with <see cref="LeaveAccessSeed"/> and <see cref="LeaveExplainerSeed"/> rows. Nothing here writes data.
/// </summary>
[TestFixture]
public sealed class LeaveBalanceExplanationTests : AccessTestFixture
{
    private static readonly string MyAnnual = $"/api/LeaveBalances/me/type/{LeaveExplainerSeed.AnnualLeaveTypeId}/explanation";

    private static TestUser EmployeeE1 => TestUsers.Employee(TestSeed.E1);
    private static TestUser ManagerM1 => TestUsers.Manager(TestSeed.M1);

    private static string Explanation(SeededEmployee employee, int leaveTypeId, string? leaveYear = null)
        => $"/api/LeaveBalances/employee/{employee.EmployeeId}/type/{leaveTypeId}/explanation"
           + (leaveYear is null ? string.Empty : $"?leaveYear={leaveYear}");

    [OneTimeSetUp]
    public async Task AddLeaveRowsAsync()
    {
        await Factory.ChangeDatabaseAsync(db => LeaveAccessSeed.AddRowsAsync(db, Factory.PrivateRootPath));
        await Factory.ChangeDatabaseAsync(LeaveExplainerSeed.AddRowsAsync);
    }

    [Test]
    public async Task I14_E1_Me_RunningTotalEndsAtTheBalance()
    {
        var user = EmployeeE1;
        var body = await ExpectStatusAsync(user, HttpMethod.Get, MyAnnual, HttpStatusCode.OK);
        var json = ParseJson(body, user, HttpMethod.Get, MyAnnual);
        var lines = json.GetProperty("lines").EnumerateArray().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("status").GetString(), Is.EqualTo("Ready"), body);
            Assert.That(json.GetProperty("employeeName").GetString(), Is.EqualTo("Eli Report"));
            Assert.That(json.GetProperty("leaveTypeName").GetString(), Is.EqualTo("Annual leave"));
            Assert.That(json.GetProperty("unitLabel").GetString(), Is.EqualTo("hours"));
            Assert.That(lines.Select(x => x.GetProperty("entryType").GetString()), Is.EqualTo(new[] { "Opening", "Accrual", "Taken", "Refund" }), body);
            Assert.That(lines.Select(x => x.GetProperty("runningTotal").GetDecimal()), Is.EqualTo(new[] { 40m, 42.92m, 26.92m, 34.92m }), body);
            Assert.That(lines[2].GetProperty("description").GetString(), Does.EndWith(", approved by Mia Manager."), body);
            Assert.That(lines[3].GetProperty("note").GetString(), Does.StartWith("Only 8.00 of 16.00 hours could be given back"), body);
            Assert.That(lines[0].GetProperty("date").GetString(), Is.EqualTo(LeaveExplainerSeed.YearStart.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)), body);
            Assert.That(json.GetProperty("closingTotal").GetDecimal(), Is.EqualTo(LeaveExplainerSeed.E1AnnualBalance));
            Assert.That(json.GetProperty("currentBalance").GetDecimal(), Is.EqualTo(LeaveExplainerSeed.E1AnnualBalance));
            Assert.That(json.GetProperty("currentBalanceText").GetString(), Is.EqualTo("34.92 hours"));
        });
    }

    [Test]
    public async Task I15_E3_HistoryNotStarted_OneNotYetItemisedLine()
    {
        var user = TestUsers.Admin;
        var path = Explanation(LeaveExplainerSeed.E3, LeaveExplainerSeed.AnnualLeaveTypeId);
        var body = await ExpectStatusAsync(user, HttpMethod.Get, path, HttpStatusCode.OK);
        var json = ParseJson(body, user, HttpMethod.Get, path);
        var lines = json.GetProperty("lines").EnumerateArray().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("status").GetString(), Is.EqualTo("HistoryNotStarted"), body);
            Assert.That(json.GetProperty("message").GetString(), Does.StartWith("This balance of 20.00 hours is correct."), body);
            Assert.That(lines, Has.Count.EqualTo(1), body);
            Assert.That(lines[0].GetProperty("entryType").GetString(), Is.EqualTo("NotYetItemised"));
            Assert.That(json.GetProperty("closingTotal").GetDecimal(), Is.EqualTo(20m));
            Assert.That(json.GetProperty("currentBalance").GetDecimal(), Is.EqualTo(20m));
        });
    }

    [Test]
    public async Task I16_Mismatch_DoesNotAddUp_NamesBothTotals()
    {
        var user = TestUsers.Admin;
        var path = Explanation(TestSeed.E1, LeaveExplainerSeed.PersonalLeaveTypeId);
        var body = await ExpectStatusAsync(user, HttpMethod.Get, path, HttpStatusCode.OK);
        var json = ParseJson(body, user, HttpMethod.Get, path);

        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("status").GetString(), Is.EqualTo("DoesNotAddUp"), body);
            Assert.That(
                json.GetProperty("message").GetString(),
                Is.EqualTo("These entries add up to 5.00 days, but the balance is 7.00 days. The leave ledger consistency check lists this balance so it can be reviewed."));
            Assert.That(json.GetProperty("closingTotal").GetDecimal(), Is.EqualTo(5m));
        });
    }

    [Test]
    public async Task I17_NoBalance_Returns200WithAMessage()
    {
        var user = EmployeeE1;
        var path = $"/api/LeaveBalances/me/type/{LeaveExplainerSeed.LongServiceLeaveTypeId}/explanation";
        var body = await ExpectStatusAsync(user, HttpMethod.Get, path, HttpStatusCode.OK);
        var json = ParseJson(body, user, HttpMethod.Get, path);

        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("status").GetString(), Is.EqualTo("NoBalance"), body);
            Assert.That(json.GetProperty("message").GetString(), Does.StartWith("There is no Long service leave balance yet."));
            Assert.That(json.GetProperty("lines").GetArrayLength(), Is.EqualTo(0));
        });
    }

    [Test]
    public async Task I18_ResponseBody_HasNoIdsAndNoInputsJson()
    {
        var bodies = new[]
        {
            await ExpectStatusAsync(EmployeeE1, HttpMethod.Get, MyAnnual, HttpStatusCode.OK),
            await ExpectStatusAsync(EmployeeE1, HttpMethod.Get, $"{MyAnnual}?leaveYear=all", HttpStatusCode.OK),
            await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Get, Explanation(LeaveExplainerSeed.E3, LeaveExplainerSeed.AnnualLeaveTypeId), HttpStatusCode.OK),
        };

        foreach (var body in bodies)
        {
            using var document = JsonDocument.Parse(body);
            var names = PropertyNames(document.RootElement).ToList();
            Assert.Multiple(() =>
            {
                Assert.That(
                    names.Where(n => n.Equals("id", StringComparison.OrdinalIgnoreCase) || n.EndsWith("Id", StringComparison.Ordinal) || n.EndsWith("Ids", StringComparison.Ordinal)),
                    Is.Empty,
                    body);
                Assert.That(names, Has.None.EqualTo("inputsJson"), body);
                Assert.That(names, Has.None.EqualTo("recordedAtUtc"), body);
                Assert.That(body, Does.Not.Contain(LeaveExplainerSeed.AnnualLeaveTypeId.ToString(System.Globalization.CultureInfo.InvariantCulture)), "no leave type id in any text");
                Assert.That(body, Does.Not.Contain(TestSeed.M1.EmployeeId + "\""), "the reviewer appears by name only");
            });
        }
    }

    [Test]
    public async Task I19_Manager_FormerAndArchivedReports_AreForbidden_DirectReportIsAllowed()
    {
        var former = await ExpectStatusAsync(ManagerM1, HttpMethod.Get, Explanation(LeaveExplainerSeed.E4, LeaveExplainerSeed.AnnualLeaveTypeId), HttpStatusCode.Forbidden);
        var archived = await ExpectStatusAsync(ManagerM1, HttpMethod.Get, Explanation(LeaveExplainerSeed.E5, LeaveExplainerSeed.AnnualLeaveTypeId), HttpStatusCode.Forbidden);
        await ExpectStatusAsync(ManagerM1, HttpMethod.Get, Explanation(LeaveExplainerSeed.E3, LeaveExplainerSeed.AnnualLeaveTypeId), HttpStatusCode.OK);

        Assert.Multiple(() =>
        {
            Assert.That(former, Is.Empty, "403 has no body");
            Assert.That(archived, Is.Empty, "403 has no body");
        });
    }

    [Test]
    public async Task I20_UnknownLeaveType_404ForAnAdmin_403WithoutAccess()
    {
        var admin = await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Get, Explanation(TestSeed.E1, 949999), HttpStatusCode.NotFound);
        var denied = await ExpectStatusAsync(EmployeeE1, HttpMethod.Get, Explanation(TestSeed.E2, 949999), HttpStatusCode.Forbidden);
        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Get, Explanation(TestSeed.E1, LeaveExplainerSeed.AnnualLeaveTypeId, "not-a-year"), HttpStatusCode.BadRequest);

        Assert.Multiple(() =>
        {
            Assert.That(admin, Does.Contain("Leave type was not found."));
            Assert.That(denied, Is.Empty, "access is checked first, so ids cannot be probed");
        });
    }

    [Test]
    public async Task I21_BalanceList_IncludesLeaveTypeNameAndUnit()
    {
        var user = EmployeeE1;
        var path = $"/api/LeaveBalances/employee/{TestSeed.E1.EmployeeId}";
        var body = await ExpectStatusAsync(user, HttpMethod.Get, path, HttpStatusCode.OK);
        var json = ParseJson(body, user, HttpMethod.Get, path);
        var annual = json.EnumerateArray()
            .Single(x => x.GetProperty("leaveTypeId").GetInt32() == LeaveExplainerSeed.AnnualLeaveTypeId);

        Assert.Multiple(() =>
        {
            Assert.That(annual.GetProperty("leaveTypeName").GetString(), Is.EqualTo("Annual leave"), body);
            Assert.That(annual.GetProperty("unitLabel").GetString(), Is.EqualTo("hours"), body);
            Assert.That(annual.GetProperty("availableAmount").GetDecimal(), Is.EqualTo(LeaveExplainerSeed.E1AnnualBalance), "existing fields unchanged");
            Assert.That(json.EnumerateArray().All(x => x.TryGetProperty("leaveTypeName", out var name) && !string.IsNullOrEmpty(name.GetString())), Is.True, body);
        });
    }

    private static IEnumerable<string> PropertyNames(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    yield return property.Name;
                    foreach (var name in PropertyNames(property.Value))
                        yield return name;
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    foreach (var name in PropertyNames(item))
                        yield return name;
                }

                break;
        }
    }
}
