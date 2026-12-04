using System.Net;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Leave;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B12 (I1 to I7): accrual and leave-year reset run once per period through <c>POST /api/LeaveOperations/...</c>.
/// A repeat is a 200 that says "already done" and changes nothing; the G1/G2 guards are 400s. InMemory enforces
/// neither the unique indexes nor the row version, so these cases prove the application check and the response shape;
/// the SQL Server fixture <c>SqlServer/LeaveAccrualRunConcurrencyTests</c> proves the database protection.
/// Every case sets up what it needs (running the earlier step again is a safe no-op), so the order does not matter.
/// </summary>
[TestFixture]
public sealed class LeaveAccrualRunTests : AccessTestFixture
{
    private const string AccrualRun = "/api/LeaveOperations/accrual/run";
    private const string YearResetRun = "/api/LeaveOperations/year-reset/run";

    private static readonly DateTime Nov20 = Utc(2026, 11, 20);
    private static readonly DateTime Dec5 = Utc(2026, 12, 5);
    private static readonly DateTime ResetStart = Utc(2027, 7, 1);

    private static readonly int[] Organizations =
    [
        LeaveAccrualRunSeed.AccrualOrganizationId,
        LeaveAccrualRunSeed.ResetOrganizationId,
    ];

    [OneTimeSetUp]
    public async Task AddAccrualRowsAsync()
    {
        await Factory.ChangeDatabaseAsync(LeaveAccrualRunSeed.AddRowsAsync);

        // B17 (L-I7): give the seeded balances their opening entries, so every case can end with sum = stored.
        foreach (var organizationId in Organizations)
        {
            await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, "/api/LeaveLedger/backfill", HttpStatusCode.OK,
                new LeaveLedgerBackfillRequestModel { OrganizationId = organizationId, DryRun = false });
        }
    }

    [TearDown]
    public async Task LedgerStillMatchesAsync()
    {
        // B17 (L-I7): after every case, each balance of both organisations equals the sum of its ledger entries.
        await LedgerAssert.MatchesBalancesAsync(Factory, Organizations);
    }

    [Test]
    [Order(1)]
    public async Task I1_FirstAccrual_Returns200_AndAccruesOnce()
    {
        var accruedBefore = await AccruedAsync(LeaveAccrualRunSeed.A1.EmployeeId);

        var json = await RunAccrualAsync(Nov20, HttpStatusCode.OK);

        var type = json.GetProperty("leaveTypes").EnumerateArray().Single();
        var runs = await AccrualRunsAsync();
        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("alreadyAccrued").GetBoolean(), Is.False, "alreadyAccrued");
            Assert.That(json.GetProperty("employeesProcessed").GetInt32(), Is.EqualTo(2), "employeesProcessed");
            Assert.That(json.GetProperty("balancesCreated").GetInt32(), Is.EqualTo(1), "A2 had no balance");
            Assert.That(json.GetProperty("balancesUpdated").GetInt32(), Is.EqualTo(2), "balancesUpdated");
            Assert.That(type.GetProperty("leaveTypeId").GetInt32(), Is.EqualTo(LeaveAccrualRunSeed.AccrualLeaveTypeId));
            Assert.That(type.GetProperty("leaveTypeName").GetString(), Is.EqualTo(LeaveAccrualRunSeed.AccrualLeaveTypeName));
            Assert.That(type.GetProperty("accrualFrequency").GetInt32(), Is.EqualTo((int)AccrualFrequency.Monthly));
            Assert.That(type.GetProperty("periodStartUtc").GetDateTime().Date, Is.EqualTo(Utc(2026, 11, 1)));
            Assert.That(type.GetProperty("periodEndUtc").GetDateTime().Date, Is.EqualTo(Utc(2026, 11, 30)));
            Assert.That(type.GetProperty("alreadyAccrued").GetBoolean(), Is.False);
            Assert.That(runs.Count(r => r.PeriodStartDate == Utc(2026, 11, 1)), Is.EqualTo(1), "one November record");
        });

        Assert.That(await AccruedAsync(LeaveAccrualRunSeed.A1.EmployeeId), Is.EqualTo(accruedBefore + LeaveAccrualRunSeed.AccrualRate));
        Assert.That(await AccruedAsync(LeaveAccrualRunSeed.A2.EmployeeId), Is.EqualTo(LeaveAccrualRunSeed.AccrualRate), "A2's new balance");
        Assert.That(await AvailableFromEndpointAsync(LeaveAccrualRunSeed.A1), Is.EqualTo(accruedBefore + LeaveAccrualRunSeed.AccrualRate));
    }

    [Test]
    [Order(2)]
    public async Task I2_SameAccrualAgain_Returns200_AlreadyAccrued_AndChangesNothing()
    {
        await RunAccrualAsync(Nov20, HttpStatusCode.OK);
        var accruedBefore = await AccruedAsync(LeaveAccrualRunSeed.A1.EmployeeId);
        var runsBefore = (await AccrualRunsAsync()).Count;

        var json = await RunAccrualAsync(Utc(2026, 11, 28), HttpStatusCode.OK);

        var accruedAfter = await AccruedAsync(LeaveAccrualRunSeed.A1.EmployeeId);
        var runsAfter = (await AccrualRunsAsync()).Count;
        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("alreadyAccrued").GetBoolean(), Is.True, "alreadyAccrued");
            Assert.That(json.GetProperty("balancesCreated").GetInt32(), Is.EqualTo(0));
            Assert.That(json.GetProperty("balancesUpdated").GetInt32(), Is.EqualTo(0));
            Assert.That(
                json.GetProperty("message").GetString(),
                Is.EqualTo("Already accrued for 1\u201330 November 2026; no balances were changed."));
            Assert.That(json.GetProperty("leaveTypes")[0].GetProperty("previousRunCompletedAtUtc").ValueKind, Is.EqualTo(JsonValueKind.String));
            Assert.That(accruedAfter, Is.EqualTo(accruedBefore), "balance unchanged");
            Assert.That(runsAfter, Is.EqualTo(runsBefore), "no new record");
        });
    }

    [Test]
    [Order(3)]
    public async Task I3_NextMonth_Returns200_AndAccruesOnceMore()
    {
        await RunAccrualAsync(Nov20, HttpStatusCode.OK);
        var accruedBefore = await AccruedAsync(LeaveAccrualRunSeed.A1.EmployeeId);

        var json = await RunAccrualAsync(Dec5, HttpStatusCode.OK);

        Assert.That(json.GetProperty("alreadyAccrued").GetBoolean(), Is.False);
        Assert.That(await AccruedAsync(LeaveAccrualRunSeed.A1.EmployeeId), Is.EqualTo(accruedBefore + LeaveAccrualRunSeed.AccrualRate));
        Assert.That((await AccrualRunsAsync()).Count(r => r.PeriodStartDate == Utc(2026, 12, 1)), Is.EqualTo(1), "one December record");
    }

    [Test]
    [Order(4)]
    public async Task I4_G2_AccrualBeforeTheLatestReset_Returns400()
    {
        await RunResetAsync(ResetStart, HttpStatusCode.OK);
        var accruedBefore = await AccruedAsync(LeaveAccrualRunSeed.B1.EmployeeId);

        var admin = TestUsers.Admin;
        var body = await ExpectStatusAsync(admin, HttpMethod.Post, AccrualRun, HttpStatusCode.BadRequest, new RunLeaveAccrualRequestModel
        {
            OrganizationId = LeaveAccrualRunSeed.ResetOrganizationId,
            AsOfUtc = Utc(2027, 6, 15),
        });

        Assert.That(
            ParseJson(body, admin, HttpMethod.Post, AccrualRun).GetProperty("message").GetString(),
            Is.EqualTo("Accrual as of 15 Jun 2027 is in a leave year that has already been reset (new year started 1 Jul 2027)."));
        Assert.That(await AccruedAsync(LeaveAccrualRunSeed.B1.EmployeeId), Is.EqualTo(accruedBefore));
    }

    [Test]
    [Order(5)]
    public async Task I5_YearResetAgain_Returns200_AlreadyReset_AndChangesNothing()
    {
        await RunResetAsync(ResetStart, HttpStatusCode.OK);
        var before = await BalanceAsync(LeaveAccrualRunSeed.BalanceB1);

        var json = await RunResetAsync(ResetStart, HttpStatusCode.OK);

        var after = await BalanceAsync(LeaveAccrualRunSeed.BalanceB1);
        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("alreadyReset").GetBoolean(), Is.True, "alreadyReset");
            Assert.That(json.GetProperty("balancesReset").GetInt32(), Is.EqualTo(0), "balancesReset");
            Assert.That(
                json.GetProperty("message").GetString(),
                Is.EqualTo("The leave year starting 1 July 2027 has already been reset; no balances were changed."));
            Assert.That(after.CarryForwardAmount, Is.EqualTo(before.CarryForwardAmount));
            Assert.That(after.AccruedAmount, Is.EqualTo(before.AccruedAmount));
            Assert.That(after.UsedAmount, Is.EqualTo(before.UsedAmount));
        });
    }

    [Test]
    [Order(6)]
    public async Task I6_G1_OlderResetAfterANewerOne_Returns400()
    {
        await RunResetAsync(ResetStart, HttpStatusCode.OK);
        var before = await BalanceAsync(LeaveAccrualRunSeed.BalanceB1);

        var admin = TestUsers.Admin;
        var body = await ExpectStatusAsync(admin, HttpMethod.Post, YearResetRun, HttpStatusCode.BadRequest, new RunLeaveYearResetRequestModel
        {
            OrganizationId = LeaveAccrualRunSeed.ResetOrganizationId,
            LeaveYearStartDateUtc = Utc(2026, 7, 1),
        });

        Assert.That(
            ParseJson(body, admin, HttpMethod.Post, YearResetRun).GetProperty("message").GetString(),
            Is.EqualTo("A later leave year (starting 1 Jul 2027) has already been reset for this organisation."));
        Assert.That((await BalanceAsync(LeaveAccrualRunSeed.BalanceB1)).CarryForwardAmount, Is.EqualTo(before.CarryForwardAmount));
    }

    private static IEnumerable<TestCaseData> AccessCases()
    {
        var employee = TestUsers.Employee(LeaveAccrualRunSeed.A1);
        var accrualBody = new RunLeaveAccrualRequestModel { OrganizationId = LeaveAccrualRunSeed.AccrualOrganizationId, AsOfUtc = Nov20 };
        var resetBody = new RunLeaveYearResetRequestModel { OrganizationId = LeaveAccrualRunSeed.ResetOrganizationId, LeaveYearStartDateUtc = ResetStart };
        yield return Case("B12-I7", employee, HttpMethod.Post, AccrualRun, HttpStatusCode.Forbidden, accrualBody);
        yield return Case("B12-I7", employee, HttpMethod.Post, YearResetRun, HttpStatusCode.Forbidden, resetBody);
        yield return Case("B12-I7", TestUsers.Anonymous, HttpMethod.Post, AccrualRun, HttpStatusCode.Unauthorized, accrualBody);
        yield return Case("B12-I7", TestUsers.Anonymous, HttpMethod.Post, YearResetRun, HttpStatusCode.Unauthorized, resetBody);
    }

    [TestCaseSource(nameof(AccessCases))]
    [Order(7)]
    public async Task I7_OnlyLeaveAdminsCanRun(TestUser user, HttpMethod method, string path, HttpStatusCode expected, object? body)
    {
        await ExpectStatusAsync(user, method, path, expected, body);
    }

    private async Task<JsonElement> RunAccrualAsync(DateTime asOf, HttpStatusCode expected)
    {
        var admin = TestUsers.Admin;
        var body = await ExpectStatusAsync(admin, HttpMethod.Post, AccrualRun, expected, new RunLeaveAccrualRequestModel
        {
            OrganizationId = LeaveAccrualRunSeed.AccrualOrganizationId,
            AsOfUtc = asOf,
        });
        return ParseJson(body, admin, HttpMethod.Post, AccrualRun);
    }

    private async Task<JsonElement> RunResetAsync(DateTime start, HttpStatusCode expected)
    {
        var admin = TestUsers.Admin;
        var body = await ExpectStatusAsync(admin, HttpMethod.Post, YearResetRun, expected, new RunLeaveYearResetRequestModel
        {
            OrganizationId = LeaveAccrualRunSeed.ResetOrganizationId,
            LeaveYearStartDateUtc = start,
        });
        return ParseJson(body, admin, HttpMethod.Post, YearResetRun);
    }

    private Task<decimal> AccruedAsync(int employeeId)
        => Factory.QueryDatabaseAsync(db => db.LeaveBalances.AsNoTracking()
            .Where(b => b.EmployeeId == employeeId)
            .Select(b => b.AccruedAmount)
            .SingleAsync());

    private Task<EMS.Domain.DbModels.LeaveBalance> BalanceAsync(int balanceId)
        => Factory.QueryDatabaseAsync(db => db.LeaveBalances.AsNoTracking().SingleAsync(b => b.Id == balanceId));

    private Task<List<EMS.Domain.DbModels.LeaveAccrualRun>> AccrualRunsAsync()
        => Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .Where(r => r.OrganizationId == LeaveAccrualRunSeed.AccrualOrganizationId && r.RunKind == LeaveAccrualRunKind.Accrual)
            .ToListAsync());

    private async Task<decimal> AvailableFromEndpointAsync(SeededEmployee employee)
    {
        var admin = TestUsers.Admin;
        var path = $"/api/LeaveBalances/employee/{employee.EmployeeId}/type/{LeaveAccrualRunSeed.AccrualLeaveTypeId}";
        var body = await ExpectStatusAsync(admin, HttpMethod.Get, path, HttpStatusCode.OK);
        return ParseJson(body, admin, HttpMethod.Get, path).GetProperty("availableAmount").GetDecimal();
    }

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);
}
