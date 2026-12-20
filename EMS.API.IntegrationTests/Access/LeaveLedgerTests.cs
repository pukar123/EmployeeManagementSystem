using System.Net;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B17 (L-I1 to L-I5): the leave ledger through the real API on InMemory. Approval and cancellation write one Taken and
/// one Refund entry; re-running an accrued month catches up a new hire; the year reset writes Forfeit, YearEndClose and
/// CarryForward; the backfill is a dry run by default, idempotent, and holds back the doubled-looking balance until it
/// is accepted; the consistency endpoint lists a hand-made difference. Every case ends with <see cref="LedgerAssert"/>.
/// InMemory enforces no unique index, check constraint or trigger: <c>SqlServer/LeaveLedgerSqlServerTests</c> proves those.
/// Each case has its own organisation (<see cref="LeaveLedgerSeed"/>), so the order does not matter.
/// </summary>
[TestFixture]
public sealed class LeaveLedgerTests : AccessTestFixture
{
    private const string AccrualRun = "/api/LeaveOperations/accrual/run";
    private const string YearResetRun = "/api/LeaveOperations/year-reset/run";
    private const string Backfill = "/api/LeaveLedger/backfill";

    private static readonly DateTime Nov30 = new(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);

    [OneTimeSetUp]
    public Task AddLedgerRowsAsync()
        => Factory.ChangeDatabaseAsync(LeaveLedgerSeed.AddRowsAsync);

    [Test]
    public async Task L_I1_ApproveThenCancel_WritesOneTakenAndOneRefund()
    {
        var approve = $"/api/LeaveRequests/{LeaveLedgerSeed.RequestLA}/approve";
        var cancel = $"/api/LeaveRequests/{LeaveLedgerSeed.RequestLA}/cancel";

        await ExpectStatusAsync(TestUsers.Manager(LeaveLedgerSeed.LM), HttpMethod.Post, approve, HttpStatusCode.OK, new ApproveLeaveRequestRequestModel());
        var afterApproval = await EntriesAsync(LeaveLedgerSeed.BalanceLA);
        await LedgerAssert.MatchesBalancesAsync(Factory, LeaveLedgerSeed.ApprovalOrganizationId);

        await ExpectStatusAsync(TestUsers.Employee(LeaveLedgerSeed.LA), HttpMethod.Post, cancel, HttpStatusCode.OK);
        var afterCancel = await EntriesAsync(LeaveLedgerSeed.BalanceLA);

        var taken = afterApproval.Single(x => x.EntryType == LeaveLedgerEntryType.Taken);
        var refund = afterCancel.Single(x => x.EntryType == LeaveLedgerEntryType.Refund);
        Assert.Multiple(() =>
        {
            Assert.That(taken.Amount, Is.EqualTo(-3m));
            Assert.That(taken.LeaveRequestId, Is.EqualTo(LeaveLedgerSeed.RequestLA));
            Assert.That(taken.Source, Is.EqualTo(LeaveLedgerSource.Approval));
            Assert.That(taken.RecordedByUserId, Is.EqualTo(LeaveLedgerSeed.LM.UserId), "the approver's user id");
            Assert.That(refund.Amount, Is.EqualTo(3m));
            Assert.That(refund.LeaveRequestId, Is.EqualTo(LeaveLedgerSeed.RequestLA));
            Assert.That(refund.Source, Is.EqualTo(LeaveLedgerSource.Cancellation));
            Assert.That(afterCancel.Count(x => x.EntryType == LeaveLedgerEntryType.Taken), Is.EqualTo(1), "one Taken");
            Assert.That(afterCancel.Sum(x => x.Amount), Is.EqualTo(12m), "back to the opening 12.00");
        });

        // D16: the entry is its own audit record; the balance change it goes with is still audited.
        var audited = await Factory.QueryDatabaseAsync(db => db.AuditTrailEntries.AsNoTracking()
            .Where(x => x.EntityName == nameof(LeaveLedgerEntry) || x.EntityName == nameof(LeaveBalance))
            .Select(x => x.EntityName)
            .ToListAsync());
        Assert.Multiple(() =>
        {
            Assert.That(audited, Does.Not.Contain(nameof(LeaveLedgerEntry)), "ledger entries are not audited");
            Assert.That(audited, Does.Contain(nameof(LeaveBalance)), "balance changes are still audited");
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, LeaveLedgerSeed.ApprovalOrganizationId);
    }

    [Test]
    public async Task L_I2_ReRunningNovember_CatchesUpANewHire()
    {
        // November is accrued by a ledger-era run (a repeat of this step is a no-op), then the new hire is entered.
        await RunAccrualAsync(Nov30);
        await Factory.ChangeDatabaseAsync(LeaveLedgerSeed.AddNewHireAsync);

        var json = await RunAccrualAsync(Nov30);

        var entries = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking()
            .Where(x => x.EmployeeId == LeaveLedgerSeed.AC.EmployeeId)
            .ToListAsync());
        var novemberRunId = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .Where(x => x.OrganizationId == LeaveLedgerSeed.AccrualOrganizationId && x.RunKind == LeaveAccrualRunKind.Accrual)
            .Select(x => x.Id)
            .SingleAsync());
        var catchUp = entries.Single();
        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("alreadyAccrued").GetBoolean(), Is.True);
            Assert.That(json.GetProperty("employeesCaughtUp").GetInt32(), Is.EqualTo(1));
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo(
                "Already accrued for 1–30 November 2026. 1 employee(s) who started or returned since were accrued for 1–30 November 2026."));
            Assert.That(json.GetProperty("leaveTypes")[0].GetProperty("catchUpEntries").GetInt32(), Is.EqualTo(1));
            Assert.That(catchUp.Source, Is.EqualTo(LeaveLedgerSource.AccrualCatchUp));
            Assert.That(catchUp.Amount, Is.EqualTo(0.61m), "11 of 30 days");
            Assert.That(catchUp.LeaveAccrualRunId, Is.EqualTo(novemberRunId), "the November run");
            Assert.That(catchUp.EffectiveDate, Is.EqualTo(Nov30));
        });

        // Running it once more writes nothing new.
        var again = await RunAccrualAsync(Nov30);
        Assert.That(again.GetProperty("employeesCaughtUp").GetInt32(), Is.EqualTo(0));
        Assert.That(
            await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x => x.EmployeeId == LeaveLedgerSeed.AC.EmployeeId)),
            Is.EqualTo(1));
        await LedgerAssert.MatchesBalancesAsync(Factory, LeaveLedgerSeed.AccrualOrganizationId);
    }

    [Test]
    public async Task L_I3_YearReset_WritesForfeitCloseAndCarry_AndStaysConsistent()
    {
        var admin = TestUsers.Admin;
        await ExpectStatusAsync(admin, HttpMethod.Post, YearResetRun, HttpStatusCode.OK, new RunLeaveYearResetRequestModel
        {
            OrganizationId = LeaveLedgerSeed.ResetOrganizationId,
            LeaveYearStartDateUtc = LeaveLedgerSeed.LeaveYearStart,
        });

        var r1 = (await EntriesAsync(LeaveLedgerSeed.BalanceR1)).Where(x => x.Source == LeaveLedgerSource.YearReset).ToList();
        var r2 = (await EntriesAsync(LeaveLedgerSeed.BalanceR2)).Where(x => x.Source == LeaveLedgerSource.YearReset).ToList();
        var r3 = (await EntriesAsync(LeaveLedgerSeed.BalanceR3)).Where(x => x.Source == LeaveLedgerSource.YearReset).ToList();
        var yearEnd = LeaveLedgerSeed.LeaveYearStart.AddDays(-1);
        Assert.Multiple(() =>
        {
            // E11: Forfeit −5 (above the cap of 10), YearEndClose −10, CarryForward +10.
            Assert.That(r1.Select(x => (x.EntryType, x.Amount)), Is.EquivalentTo(new[]
            {
                (LeaveLedgerEntryType.Forfeit, -5m),
                (LeaveLedgerEntryType.YearEndClose, -10m),
                (LeaveLedgerEntryType.CarryForward, 10m),
            }));
            Assert.That(r1.Single(x => x.EntryType == LeaveLedgerEntryType.Forfeit).EffectiveDate, Is.EqualTo(yearEnd));
            Assert.That(r1.Single(x => x.EntryType == LeaveLedgerEntryType.Forfeit).LeavePolicyRuleId, Is.EqualTo(LeaveLedgerSeed.CappedRuleId));
            Assert.That(r1.Single(x => x.EntryType == LeaveLedgerEntryType.CarryForward).EffectiveDate, Is.EqualTo(LeaveLedgerSeed.LeaveYearStart));
            Assert.That(r1.Select(x => x.LeaveAccrualRunId).Distinct().Count(), Is.EqualTo(1), "one reset run");
            Assert.That(r1.All(x => x.LeaveAccrualRunId.HasValue), Is.True);

            // E12: Forfeit +3 (deficit written off), nothing carried.
            Assert.That(r2.Select(x => (x.EntryType, x.Amount)), Is.EquivalentTo(new[] { (LeaveLedgerEntryType.Forfeit, 3m) }));

            // E13: no cap, YearEndClose −15 and CarryForward +15.
            Assert.That(r3.Select(x => (x.EntryType, x.Amount)), Is.EquivalentTo(new[]
            {
                (LeaveLedgerEntryType.YearEndClose, -15m),
                (LeaveLedgerEntryType.CarryForward, 15m),
            }));
        });

        var path = $"/api/LeaveLedger/consistency?organizationId={LeaveLedgerSeed.ResetOrganizationId}";
        var body = await ExpectStatusAsync(admin, HttpMethod.Get, path, HttpStatusCode.OK);
        var report = ParseJson(body, admin, HttpMethod.Get, path);
        Assert.Multiple(() =>
        {
            Assert.That(report.GetProperty("balancesChecked").GetInt32(), Is.EqualTo(3));
            Assert.That(report.GetProperty("balancesWithDifference").GetInt32(), Is.EqualTo(0));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, LeaveLedgerSeed.ResetOrganizationId);
    }

    [Test]
    public async Task L_I4_Backfill_DryRunThenRealRunThenRepeat_ThenAcceptTheFlaggedBalance()
    {
        // Dry run: counts and the flagged balance, nothing written.
        var dryRun = await BackfillAsync(new LeaveLedgerBackfillRequestModel { OrganizationId = LeaveLedgerSeed.BackfillOrganizationId });
        Assert.Multiple(() =>
        {
            Assert.That(dryRun.GetProperty("dryRun").GetBoolean(), Is.True, "dry run by default");
            Assert.That(dryRun.GetProperty("balancesExamined").GetInt32(), Is.EqualTo(3));
            Assert.That(dryRun.GetProperty("openingEntriesCreated").GetInt32(), Is.EqualTo(2));
            Assert.That(FlaggedIds(dryRun, "flaggedSkipped"), Is.EqualTo(new[] { LeaveLedgerSeed.BalanceBF3 }));
            Assert.That(dryRun.GetProperty("consistencyAfter").ValueKind, Is.EqualTo(JsonValueKind.Null));
        });
        Assert.That(await EntryCountAsync(LeaveLedgerSeed.BackfillOrganizationId), Is.EqualTo(0), "the dry run wrote nothing");

        // Real run: one opening per unflagged balance (zero included); only the flagged one still differs.
        var real = await BackfillAsync(new LeaveLedgerBackfillRequestModel { OrganizationId = LeaveLedgerSeed.BackfillOrganizationId, DryRun = false });
        var openingBf1 = (await EntriesAsync(LeaveLedgerSeed.BalanceBF1)).Single();
        var openingBf2 = (await EntriesAsync(LeaveLedgerSeed.BalanceBF2)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(real.GetProperty("openingEntriesCreated").GetInt32(), Is.EqualTo(2));
            Assert.That(real.GetProperty("consistencyAfter").GetProperty("balancesWithDifference").GetInt32(), Is.EqualTo(1), "only the flagged balance");
            Assert.That(openingBf1.EntryType, Is.EqualTo(LeaveLedgerEntryType.Opening));
            Assert.That(openingBf1.Amount, Is.EqualTo(16.20m));
            Assert.That(openingBf1.Source, Is.EqualTo(LeaveLedgerSource.Backfill));
            Assert.That(openingBf2.Amount, Is.EqualTo(0m));
        });

        // Repeat: nothing new.
        var repeat = await BackfillAsync(new LeaveLedgerBackfillRequestModel { OrganizationId = LeaveLedgerSeed.BackfillOrganizationId, DryRun = false });
        Assert.Multiple(() =>
        {
            Assert.That(repeat.GetProperty("openingEntriesCreated").GetInt32(), Is.EqualTo(0));
            Assert.That(repeat.GetProperty("alreadyHadOpening").GetInt32(), Is.EqualTo(2));
            Assert.That(FlaggedIds(repeat, "flaggedSkipped"), Is.EqualTo(new[] { LeaveLedgerSeed.BalanceBF3 }));
        });

        // Accept the flagged balance by id.
        var accepted = await BackfillAsync(new LeaveLedgerBackfillRequestModel
        {
            OrganizationId = LeaveLedgerSeed.BackfillOrganizationId,
            DryRun = false,
            AcceptFlaggedBalanceIds = [LeaveLedgerSeed.BalanceBF3],
        });
        var openingBf3 = (await EntriesAsync(LeaveLedgerSeed.BalanceBF3)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(FlaggedIds(accepted, "flaggedAccepted"), Is.EqualTo(new[] { LeaveLedgerSeed.BalanceBF3 }));
            Assert.That(accepted.GetProperty("consistencyAfter").GetProperty("balancesWithDifference").GetInt32(), Is.EqualTo(0));
            Assert.That(openingBf3.Amount, Is.EqualTo(23m));
            Assert.That(openingBf3.Note, Is.EqualTo("Reviewed: matched the old year-reset doubling pattern and accepted as correct."));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, LeaveLedgerSeed.BackfillOrganizationId);
    }

    [Test]
    public async Task L_I5_Consistency_ListsAHandMadeDifference_AndAMissingOpening()
    {
        // A stray entry written straight into the database: the stored 13.00 now differs from the ledger's 12.50.
        await Factory.ChangeDatabaseAsync(db =>
        {
            db.LeaveLedgerEntries.Add(new LeaveLedgerEntry
            {
                OrganizationId = LeaveLedgerSeed.ConsistencyOrganizationId,
                LeaveBalanceId = LeaveLedgerSeed.BalanceCS1,
                EmployeeId = LeaveLedgerSeed.CS1.EmployeeId,
                LeaveTypeId = LeaveLedgerSeed.ConsistencyLeaveTypeId,
                EntryType = LeaveLedgerEntryType.Forfeit,
                Amount = -0.50m,
                EffectiveDate = new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc),
                RecordedAtUtc = DateTime.UtcNow,
                Source = LeaveLedgerSource.YearReset,
            });
            return Task.CompletedTask;
        });

        var admin = TestUsers.Admin;
        var path = $"/api/LeaveLedger/consistency?organizationId={LeaveLedgerSeed.ConsistencyOrganizationId}";
        var body = await ExpectStatusAsync(admin, HttpMethod.Get, path, HttpStatusCode.OK);
        var report = ParseJson(body, admin, HttpMethod.Get, path);

        var items = report.GetProperty("items").EnumerateArray().ToList();
        var drift = items.Single(x => x.GetProperty("balanceId").GetInt32() == LeaveLedgerSeed.BalanceCS1);
        var preLedger = items.Single(x => x.GetProperty("balanceId").GetInt32() == LeaveLedgerSeed.BalanceCS2);
        Assert.Multiple(() =>
        {
            Assert.That(report.GetProperty("balancesChecked").GetInt32(), Is.EqualTo(2));
            Assert.That(report.GetProperty("balancesWithDifference").GetInt32(), Is.EqualTo(2));
            Assert.That(drift.GetProperty("storedBalance").GetDecimal(), Is.EqualTo(13m));
            Assert.That(drift.GetProperty("ledgerTotal").GetDecimal(), Is.EqualTo(12.50m));
            Assert.That(drift.GetProperty("difference").GetDecimal(), Is.EqualTo(0.50m));
            Assert.That(drift.GetProperty("problem").GetString(), Is.EqualTo("Difference"));
            Assert.That(drift.GetProperty("employeeNumber").GetString(), Is.EqualTo("T-CS1-B17"));
            Assert.That(preLedger.GetProperty("storedBalance").GetDecimal(), Is.EqualTo(8m));
            Assert.That(preLedger.GetProperty("problem").GetString(), Is.EqualTo("NoOpeningEntry"));
        });
    }

    private async Task<JsonElement> RunAccrualAsync(DateTime asOf)
    {
        var admin = TestUsers.Admin;
        var body = await ExpectStatusAsync(admin, HttpMethod.Post, AccrualRun, HttpStatusCode.OK, new RunLeaveAccrualRequestModel
        {
            OrganizationId = LeaveLedgerSeed.AccrualOrganizationId,
            AsOfUtc = asOf,
        });
        return ParseJson(body, admin, HttpMethod.Post, AccrualRun);
    }

    private async Task<JsonElement> BackfillAsync(LeaveLedgerBackfillRequestModel request)
    {
        var admin = TestUsers.Admin;
        var body = await ExpectStatusAsync(admin, HttpMethod.Post, Backfill, HttpStatusCode.OK, request);
        return ParseJson(body, admin, HttpMethod.Post, Backfill);
    }

    private static int[] FlaggedIds(JsonElement result, string property)
        => result.GetProperty(property).EnumerateArray().Select(x => x.GetProperty("balanceId").GetInt32()).ToArray();

    private Task<List<LeaveLedgerEntry>> EntriesAsync(int balanceId)
        => Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking()
            .Where(x => x.LeaveBalanceId == balanceId)
            .OrderBy(x => x.Id)
            .ToListAsync());

    private Task<int> EntryCountAsync(int organizationId)
        => Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x => x.OrganizationId == organizationId));
}
