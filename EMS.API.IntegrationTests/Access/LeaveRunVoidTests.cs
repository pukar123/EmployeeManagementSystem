using System.Net;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B19: listing, previewing and voiding accrual runs and year resets through the real API on InMemory, then running
/// the period or leave year again. Each case has its own organisation (<see cref="LeaveRunVoidSeed"/>). The caller is a
/// full admin (voiding is for full admins only until B33). Every case ends with <see cref="LedgerAssert"/>.
/// </summary>
[TestFixture]
public sealed class LeaveRunVoidTests : AccessTestFixture
{
    private const string AccrualRun = "/api/LeaveOperations/accrual/run";
    private const string YearResetRun = "/api/LeaveOperations/year-reset/run";
    private const string VoidReason = "October run used 29.2 instead of 2.92 hours.";

    // One admin for the whole fixture, so the audit rows can be matched to its user id.
    private static readonly TestUser Admin = TestUsers.Admin;

    private static string Runs(int organizationId, bool includeVoided = true)
        => $"/api/LeaveOperations/runs?organizationId={organizationId}&includeVoided={(includeVoided ? "true" : "false")}";

    private static string Preview(int runId) => $"/api/LeaveOperations/runs/{runId}/void-preview";

    private static string Void(int runId) => $"/api/LeaveOperations/runs/{runId}/void";

    [OneTimeSetUp]
    public Task AddRowsAsync() => Factory.ChangeDatabaseAsync(LeaveRunVoidSeed.AddRowsAsync);

    // ---------- AC 30, 31, 33, 35, 36, 39, 59: accrual void, then the period again ----------

    [Test]
    public async Task B19_V1_AccrualVoid_ReversesEveryEntry_IncludingCatchUps_AndThePeriodCanBeRunAgain()
    {
        const int org = LeaveRunVoidSeed.AccrualOrganizationId;
        var today = DateTime.UtcNow.Date;

        await RunAccrualAsync(org, today);
        await Factory.ChangeDatabaseAsync(LeaveRunVoidSeed.AddNewHireAsync);
        var catchUp = await RunAccrualAsync(org, today);
        Assert.That(catchUp.GetProperty("employeesCaughtUp").GetInt32(), Is.EqualTo(1), "the new hire is caught up into the same run");

        var run = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .SingleAsync(x => x.OrganizationId == org && x.RecordsLedgerEntries && x.VoidedAtUtc == null));

        // AC 39: the list and the preview, which writes nothing.
        var list = await GetJsonAsync(Runs(org));
        var listed = list.EnumerateArray().ToList();
        var entriesBefore = await CountEntriesAsync(org);
        var preview = await GetJsonAsync(Preview(run.Id));
        Assert.Multiple(() =>
        {
            Assert.That(listed.Select(x => x.GetProperty("status").GetString()), Is.EqualTo(new[] { "Live", "BeforeLedger" }));
            Assert.That(listed[0].GetProperty("entriesCount").GetInt32(), Is.EqualTo(3));
            Assert.That(listed[0].GetProperty("balancesAffected").GetInt32(), Is.EqualTo(3));
            Assert.That(listed[0].GetProperty("canVoid").GetBoolean(), Is.True);
            Assert.That(listed[1].GetProperty("canVoid").GetBoolean(), Is.False);
            Assert.That(listed[1].GetProperty("cannotVoidReason").GetString(), Does.Contain("recorded before the detailed leave history started"));
            Assert.That(preview.GetProperty("entriesToReverse").GetInt32(), Is.EqualTo(3));
            Assert.That(preview.GetProperty("employeesAffected").GetInt32(), Is.EqualTo(3));
            Assert.That(preview.GetProperty("balancesGoingNegative").GetInt32(), Is.EqualTo(0));
            Assert.That(preview.GetProperty("summaryText").GetString(), Does.StartWith("Takes back ").And.EndWith(" of Annual leave from 3 employees."));
        });
        Assert.That(await CountEntriesAsync(org), Is.EqualTo(entriesBefore), "the preview writes nothing");

        // AC 37 and 30.
        await ExpectStatusAsync(Admin, HttpMethod.Post, Void(run.Id), HttpStatusCode.BadRequest, new VoidLeaveRunRequestModel { Reason = "too short" });
        var voidBody = await ExpectStatusAsync(Admin, HttpMethod.Post, Void(run.Id), HttpStatusCode.OK, new VoidLeaveRunRequestModel { Reason = VoidReason });

        var entries = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking().Where(x => x.OrganizationId == org).ToListAsync());
        var originals = entries.Where(x => x.LeaveAccrualRunId == run.Id).ToList();
        var reversals = entries.Where(x => x.EntryType == LeaveLedgerEntryType.Reversal).ToList();
        var voided = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking().SingleAsync(x => x.Id == run.Id));
        Assert.Multiple(() =>
        {
            Assert.That(voidBody, Does.Contain("Run voided. You can now run accrual for"));
            Assert.That(originals.Count(x => x.Source == LeaveLedgerSource.AccrualCatchUp), Is.EqualTo(1), "AC 33: the catch-up belongs to the run");
            Assert.That(reversals, Has.Count.EqualTo(3));
            foreach (var original in originals)
            {
                var reversal = reversals.Single(x => x.ReversesEntryId == original.Id);
                Assert.That(reversal.Amount, Is.EqualTo(-original.Amount));
                Assert.That(reversal.EffectiveDate, Is.EqualTo(original.EffectiveDate));
                Assert.That(reversal.Source, Is.EqualTo(LeaveLedgerSource.RunVoid));
                Assert.That(reversal.Reason, Is.EqualTo(VoidReason));
            }

            Assert.That(voided.VoidedAtUtc, Is.Not.Null);
            Assert.That(voided.VoidedByUserId, Is.EqualTo(Admin.UserId));
            Assert.That(voided.VoidReason, Is.EqualTo(VoidReason));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, org);

        // AC 36 and 35.
        var again = await ExpectStatusAsync(Admin, HttpMethod.Post, Void(run.Id), HttpStatusCode.BadRequest, new VoidLeaveRunRequestModel { Reason = VoidReason });
        var preLedger = await ExpectStatusAsync(Admin, HttpMethod.Post, Void(LeaveRunVoidSeed.PreLedgerRunId), HttpStatusCode.BadRequest, new VoidLeaveRunRequestModel { Reason = VoidReason });
        Assert.Multiple(() =>
        {
            Assert.That(again, Does.Contain("This run was already voided on"));
            Assert.That(preLedger, Does.Contain("recorded before the detailed leave history started"));
        });

        // AC 59 and 60: the run and the balances are audited; the void's reversals are not.
        var audits = await Factory.QueryDatabaseAsync(db => db.AuditTrailEntries.AsNoTracking().ToListAsync());
        Assert.Multiple(() =>
        {
            var runAudit = audits
                .Where(x => x.EntityName == nameof(LeaveAccrualRun) && x.Action == "Modified" && x.EntityKey.Contains($":{run.Id}}}", StringComparison.Ordinal)
                            && (x.NewValuesJson ?? string.Empty).Contains(VoidReason, StringComparison.Ordinal))
                .ToList();
            Assert.That(runAudit, Has.Count.EqualTo(1));
            Assert.That(runAudit[0].NewValuesJson, Does.Contain("VoidedAtUtc").And.Contain("VoidedByUserId").And.Contain(VoidReason));
            Assert.That(runAudit[0].ActorUserId, Is.EqualTo(Admin.UserId));
            Assert.That(runAudit[0].CorrelationId, Is.Not.Null.And.Not.Empty);
            Assert.That(
                audits.Count(x => x.EntityName == nameof(LeaveBalance) && x.Action == "Modified" && x.CorrelationId == runAudit[0].CorrelationId),
                Is.EqualTo(3),
                "one balance row per changed balance, in the same request");
            Assert.That(audits.Count(x => x.EntityName == nameof(LeaveLedgerEntry)), Is.EqualTo(0), "no ledger audit rows for runs or voids");
        });

        // AC 31: the period is free again; every employee is accrued by a new live run.
        var rerun = await RunAccrualAsync(org, today);
        var runsAfter = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .Where(x => x.OrganizationId == org && x.RecordsLedgerEntries)
            .ToListAsync());
        var newRun = runsAfter.Single(x => x.VoidedAtUtc == null);
        var newEntries = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking()
            .Where(x => x.LeaveAccrualRunId == newRun.Id)
            .ToListAsync());
        Assert.Multiple(() =>
        {
            Assert.That(rerun.GetProperty("alreadyAccrued").GetBoolean(), Is.False);
            Assert.That(rerun.GetProperty("message").GetString(), Does.Not.Contain("Already accrued"));
            Assert.That(runsAfter, Has.Count.EqualTo(2), "AC 32: the voided run and one new run for the period");
            Assert.That(newRun.PeriodStartDate, Is.EqualTo(run.PeriodStartDate));
            Assert.That(newEntries.Select(x => x.EmployeeId).OrderBy(x => x), Is.EqualTo(new[]
            {
                LeaveRunVoidSeed.VA1.EmployeeId,
                LeaveRunVoidSeed.VA2.EmployeeId,
                LeaveRunVoidSeed.VA3.EmployeeId,
            }));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, org);
    }

    // ---------- AC 38, 40, 41, 44, 54: year reset void, accrual before its start, then the year again ----------

    [Test]
    public async Task B19_V2_ResetVoid_RestoresTheYearEndAmounts_UnblocksG2_AndTheYearCanBeResetAgain()
    {
        const int org = LeaveRunVoidSeed.ResetOrganizationId;
        var start = LeaveRunVoidSeed.NextLeaveYearStart;
        await ExpectStatusAsync(Admin, HttpMethod.Post, YearResetRun, HttpStatusCode.OK, new RunLeaveYearResetRequestModel { OrganizationId = org, LeaveYearStartDateUtc = start });
        var reset = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .SingleAsync(x => x.OrganizationId == org && x.RunKind == LeaveAccrualRunKind.YearReset));

        // G2 refuses accrual before the reset's start while it is live.
        await ExpectStatusAsync(Admin, HttpMethod.Post, AccrualRun, HttpStatusCode.BadRequest, new RunLeaveAccrualRequestModel { OrganizationId = org, AsOfUtc = DateTime.UtcNow.Date });

        var preview = await GetJsonAsync(Preview(reset.Id));
        const string reason = "Carry-forward cap was set to 40 instead of 76 hours.";
        var refused = await ExpectStatusAsync(Admin, HttpMethod.Post, Void(reset.Id), HttpStatusCode.BadRequest, new VoidLeaveRunRequestModel { Reason = reason });
        await ExpectStatusAsync(Admin, HttpMethod.Post, Void(reset.Id), HttpStatusCode.OK, new VoidLeaveRunRequestModel { Reason = reason, AllowNegativeBalance = true });

        var balances = await Factory.QueryDatabaseAsync(db => db.LeaveBalances.AsNoTracking()
            .Where(x => x.OrganizationId == org)
            .OrderBy(x => x.Id)
            .ToListAsync());
        Assert.Multiple(() =>
        {
            Assert.That(preview.GetProperty("canVoid").GetBoolean(), Is.True);
            Assert.That(preview.GetProperty("entriesToReverse").GetInt32(), Is.EqualTo(7));
            Assert.That(preview.GetProperty("balancesGoingNegative").GetInt32(), Is.EqualTo(1));
            Assert.That(preview.GetProperty("negativeExamples")[0].GetProperty("employeeName").GetString(), Is.EqualTo("Rex Deficit"));
            Assert.That(refused, Does.Contain("would leave 1 balance below zero"), "AC 38");
            Assert.That(balances.Select(x => x.OpeningBalance), Is.EqualTo(new[] { 50m, -4m, 90m }), "AC 40: the year-end amounts");
            Assert.That(balances.All(x => x.CarryForwardAmount == 0m), Is.True);
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, org);

        // AC 54: the reversal lines read as reset voids, with the reason.
        var explanation = await GetJsonAsync($"/api/LeaveBalances/employee/{LeaveRunVoidSeed.VR1.EmployeeId}/type/{LeaveRunVoidSeed.ResetLeaveTypeId}/explanation?leaveYear=all");
        var reversalLines = explanation.GetProperty("lines").EnumerateArray().Where(x => x.GetProperty("entryType").GetString() == "Reversal").ToList();
        Assert.Multiple(() =>
        {
            Assert.That(reversalLines, Has.Count.EqualTo(3));
            Assert.That(reversalLines.All(x => x.GetProperty("entryLabel").GetString() == "Reversed (reset voided)"), Is.True);
            Assert.That(reversalLines.All(x => x.GetProperty("reason").GetString() == reason), Is.True);
            Assert.That(reversalLines.Select(x => x.GetProperty("description").GetString()), Has.Some.StartWith("Takes back the carry-forward into the leave year starting"));
        });

        // AC 44: the voided reset no longer stops accrual before its start.
        await ExpectStatusAsync(Admin, HttpMethod.Post, AccrualRun, HttpStatusCode.OK, new RunLeaveAccrualRequestModel { OrganizationId = org, AsOfUtc = DateTime.UtcNow.Date });

        // AC 41: the leave year is reset again as new.
        var rerunBody = await ExpectStatusAsync(Admin, HttpMethod.Post, YearResetRun, HttpStatusCode.OK, new RunLeaveYearResetRequestModel { OrganizationId = org, LeaveYearStartDateUtc = start });
        var rerun = ParseJson(rerunBody, Admin, HttpMethod.Post, YearResetRun);
        var liveResets = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .CountAsync(x => x.OrganizationId == org && x.RunKind == LeaveAccrualRunKind.YearReset && x.VoidedAtUtc == null));
        Assert.Multiple(() =>
        {
            Assert.That(rerun.GetProperty("alreadyReset").GetBoolean(), Is.False, rerunBody);
            Assert.That(liveResets, Is.EqualTo(1));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, org);
    }

    // ---------- AC 42: a later run blocks the reset void ----------

    [Test]
    public async Task B19_V3_ResetFollowedByALaterAccrualRun_CannotBeVoided()
    {
        const int org = LeaveRunVoidSeed.BlockedByRunOrganizationId;
        var start = LeaveRunVoidSeed.NextLeaveYearStart;
        await ExpectStatusAsync(Admin, HttpMethod.Post, YearResetRun, HttpStatusCode.OK, new RunLeaveYearResetRequestModel { OrganizationId = org, LeaveYearStartDateUtc = start });
        await RunAccrualAsync(org, start);
        var reset = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .SingleAsync(x => x.OrganizationId == org && x.RunKind == LeaveAccrualRunKind.YearReset));

        var body = await ExpectStatusAsync(Admin, HttpMethod.Post, Void(reset.Id), HttpStatusCode.BadRequest, new VoidLeaveRunRequestModel { Reason = VoidReason, AllowNegativeBalance = true });
        var preview = await GetJsonAsync(Preview(reset.Id));

        Assert.Multiple(() =>
        {
            Assert.That(body, Does.Contain("Void the later runs first: Accrual — Annual leave"));
            Assert.That(preview.GetProperty("canVoid").GetBoolean(), Is.False);
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, org);
    }

    // ---------- AC 43: approved leave after the reset blocks its void ----------

    [Test]
    public async Task B19_V4_ResetFollowedByAnApproval_CannotBeVoided()
    {
        const int org = LeaveRunVoidSeed.BlockedByApprovalOrganizationId;
        await ExpectStatusAsync(Admin, HttpMethod.Post, YearResetRun, HttpStatusCode.OK, new RunLeaveYearResetRequestModel { OrganizationId = org, LeaveYearStartDateUtc = LeaveRunVoidSeed.NextLeaveYearStart });
        await ExpectStatusAsync(TestUsers.Manager(LeaveRunVoidSeed.VM), HttpMethod.Post, $"/api/LeaveRequests/{LeaveRunVoidSeed.RequestVP1}/approve", HttpStatusCode.OK, new ApproveLeaveRequestRequestModel());
        var reset = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .SingleAsync(x => x.OrganizationId == org && x.RunKind == LeaveAccrualRunKind.YearReset));

        var body = await ExpectStatusAsync(Admin, HttpMethod.Post, Void(reset.Id), HttpStatusCode.BadRequest, new VoidLeaveRunRequestModel { Reason = VoidReason, AllowNegativeBalance = true });
        var stillLive = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking().SingleAsync(x => x.Id == reset.Id));

        Assert.Multiple(() =>
        {
            Assert.That(body, Does.Contain("Leave has changed since this year reset"));
            Assert.That(stillLive.VoidedAtUtc, Is.Null);
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, org);
    }

    // ---------- helpers ----------

    private async Task<JsonElement> RunAccrualAsync(int organizationId, DateTime asOf)
    {
        var body = await ExpectStatusAsync(Admin, HttpMethod.Post, AccrualRun, HttpStatusCode.OK, new RunLeaveAccrualRequestModel { OrganizationId = organizationId, AsOfUtc = asOf });
        return ParseJson(body, Admin, HttpMethod.Post, AccrualRun);
    }

    private async Task<JsonElement> GetJsonAsync(string path)
    {
        var body = await ExpectStatusAsync(Admin, HttpMethod.Get, path, HttpStatusCode.OK);
        return ParseJson(body, Admin, HttpMethod.Get, path);
    }

    private Task<int> CountEntriesAsync(int organizationId)
        => Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x => x.OrganizationId == organizationId));
}
