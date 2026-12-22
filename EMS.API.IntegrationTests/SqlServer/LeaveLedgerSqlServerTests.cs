using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// B17 L-S1 to L-S12 on a real SQL Server: the ledger's schema, the append-only trigger, the filtered unique indexes and
/// check constraints, and that a clash on any balance-changing path saves no entry (InMemory checks none of these).
/// Clashes come from the one-shot <see cref="OneShotClashInterceptor"/>; the real two-approval race from
/// <see cref="LeaveBalanceSaveBarrierInterceptor"/>. Each case has its own organisation or rows, and every case ends
/// with <see cref="LedgerAssert"/> (sum of entries = stored balance) for the organisations it touched.
/// </summary>
public sealed class LeaveLedgerSqlServerTests : SqlServerTestFixture
{
    private const decimal AccrualRate = 2m;

    private static readonly JsonSerializerOptions ApiJson = new(JsonSerializerDefaults.Web);
    private static readonly DateTime AsOf = new(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime LeaveYearStart = new(2027, 7, 1, 0, 0, 0, DateTimeKind.Utc);

    private OneShotClashInterceptor? _clash;
    private LeaveBalanceSaveBarrierInterceptor? _barrier;

    // L-S1 to L-S3.
    private SeededOrganization _schemaOrg = null!;
    private int _schemaLeaveTypeId;
    private int _schemaBalanceId;
    private int _constraintBalanceId;
    private int _constraintBalance2Id;
    private int _constraintRequestId;
    private int _constraintRequest2Id;

    // L-S4, L-S5 and L-S9.
    private SeededOrganization _approvalOrg = null!;
    private SeededEmployee _manager = null!;
    private SeededEmployee _cancelEmployee = null!;
    private int _approveBalanceId;
    private int _approveRequestId;
    private int _cancelBalanceId;
    private int _cancelRequestId;
    private int _raceBalanceId;
    private int _raceRequest1Id;
    private int _raceRequest2Id;

    // L-S6.
    private SeededOrganization _accrualOrg = null!;
    private int _accrualClashBalanceId;

    // L-S7.
    private SeededOrganization _resetOrg = null!;
    private int _resetBalanceId;

    // L-S8.
    private SeededOrganization _catchUpOrg = null!;
    private int _catchUpLeaveTypeId;

    // L-S10 and L-S11.
    private SeededOrganization _backfillOrg = null!;
    private int _backfillNormalBalanceId;
    private int _backfillFlaggedBalanceId;
    private SeededOrganization _backfillClashOrg = null!;
    private int _backfillClashBalanceId;

    // L-S12.
    private SeededOrganization _flagOrg = null!;
    private int _flagLeaveTypeId;
    private int _flagBalanceId;

    private OneShotClashInterceptor Clash
        => _clash ?? throw new InvalidOperationException("The clash interceptor was not created.");

    private LeaveBalanceSaveBarrierInterceptor Barrier
        => _barrier ?? throw new InvalidOperationException("The barrier interceptor was not created.");

    protected override IReadOnlyList<IInterceptor> CreateAppInterceptors(string appConnectionString)
    {
        _clash = new OneShotClashInterceptor(appConnectionString);
        _barrier = new LeaveBalanceSaveBarrierInterceptor();
        return [_clash, _barrier];
    }

    [OneTimeSetUp]
    public async Task SeedAsync()
    {
        // Balances that start consistent: the backfill below gives each its opening entry.
        _schemaOrg = await Seed.AddOrganizationAsync("B17 Schema Org");
        _schemaLeaveTypeId = await Seed.AddLeaveTypeAsync(_schemaOrg, "B17 Schema Leave");
        var schemaEmployee = await Seed.AddEmployeeAsync(_schemaOrg, "SC");
        _schemaBalanceId = await Seed.AddLeaveBalanceAsync(schemaEmployee, _schemaOrg, _schemaLeaveTypeId, 5m);

        await Seed.GrantMenuAsync(TestSeed.ManagerRoleKey, TestSeed.ManagerTeamMenuKey);
        _approvalOrg = await Seed.AddOrganizationAsync("B17 Approval Org");
        _manager = await Seed.AddEmployeeAsync(_approvalOrg, "LM");
        var approveEmployee = await Seed.AddEmployeeAsync(_approvalOrg, "LP", _manager);
        _cancelEmployee = await Seed.AddEmployeeAsync(_approvalOrg, "LQ", _manager);
        var raceEmployee = await Seed.AddEmployeeAsync(_approvalOrg, "LR", _manager);
        var approvalLeaveType = await Seed.AddLeaveTypeAsync(_approvalOrg, "B17 Approval Leave");
        _approveBalanceId = await Seed.AddLeaveBalanceAsync(approveEmployee, _approvalOrg, approvalLeaveType, 10m);
        _cancelBalanceId = await Seed.AddLeaveBalanceAsync(_cancelEmployee, _approvalOrg, approvalLeaveType, 10m);
        _raceBalanceId = await Seed.AddLeaveBalanceAsync(raceEmployee, _approvalOrg, approvalLeaveType, 10m);
        _approveRequestId = await Seed.AddPendingLeaveRequestAsync(approveEmployee, _approvalOrg, approvalLeaveType, Day(2027, 6, 1));
        _cancelRequestId = await Seed.AddPendingLeaveRequestAsync(_cancelEmployee, _approvalOrg, approvalLeaveType, Day(2027, 6, 1));
        _raceRequest1Id = await Seed.AddPendingLeaveRequestAsync(raceEmployee, _approvalOrg, approvalLeaveType, Day(2027, 6, 1));
        _raceRequest2Id = await Seed.AddPendingLeaveRequestAsync(raceEmployee, _approvalOrg, approvalLeaveType, Day(2027, 6, 8));

        _accrualOrg = await Seed.AddOrganizationAsync("B17 Accrual Clash Org");
        var accrualLeaveType = await Seed.AddLeaveTypeAsync(_accrualOrg, "B17 Accrual Leave");
        await Seed.AddLeavePolicyRuleAsync(_accrualOrg, accrualLeaveType, AccrualRate);
        _accrualClashBalanceId = await Seed.AddLeaveBalanceAsync(await Seed.AddEmployeeAsync(_accrualOrg, "AC"), _accrualOrg, accrualLeaveType, 10m);
        await Seed.AddLeaveBalanceAsync(await Seed.AddEmployeeAsync(_accrualOrg, "AO"), _accrualOrg, accrualLeaveType, 10m);

        _resetOrg = await Seed.AddOrganizationAsync("B17 Reset Clash Org");
        var resetLeaveType = await Seed.AddLeaveTypeAsync(_resetOrg, "B17 Reset Leave");
        await Seed.AddLeavePolicyRuleAsync(_resetOrg, resetLeaveType, 1m, maximumCarryForward: 10m);
        _resetBalanceId = await Seed.AddLeaveBalanceAsync(await Seed.AddEmployeeAsync(_resetOrg, "YR"), _resetOrg, resetLeaveType, 15m);

        _flagOrg = await Seed.AddOrganizationAsync("B17 Run Flag Org");
        _flagLeaveTypeId = await Seed.AddLeaveTypeAsync(_flagOrg, "B17 Run Flag Leave");
        await Seed.AddLeavePolicyRuleAsync(_flagOrg, _flagLeaveTypeId, AccrualRate);
        _flagBalanceId = await Seed.AddLeaveBalanceAsync(await Seed.AddEmployeeAsync(_flagOrg, "FZ"), _flagOrg, _flagLeaveTypeId, 3m);

        var initial = await BackfillAsync(organizationId: null, dryRun: false, accepted: [], HttpStatusCode.OK);
        Assert.That(initial.GetProperty("consistencyAfter").GetProperty("balancesWithDifference").GetInt32(), Is.EqualTo(0), "set-up backfill");

        // Balances that start with no entries.
        var constraintEmployee = await Seed.AddEmployeeAsync(_schemaOrg, "CK");
        _constraintBalanceId = await Seed.AddLeaveBalanceAsync(constraintEmployee, _schemaOrg, _schemaLeaveTypeId, 0m);
        _constraintRequestId = await Seed.AddPendingLeaveRequestAsync(constraintEmployee, _schemaOrg, _schemaLeaveTypeId, Day(2027, 3, 1));
        _constraintRequest2Id = await Seed.AddPendingLeaveRequestAsync(constraintEmployee, _schemaOrg, _schemaLeaveTypeId, Day(2027, 3, 8));
        _constraintBalance2Id = await Seed.AddLeaveBalanceAsync(await Seed.AddEmployeeAsync(_schemaOrg, "CK2"), _schemaOrg, _schemaLeaveTypeId, 0m);

        _catchUpOrg = await Seed.AddOrganizationAsync("B17 Catch-up Org");
        _catchUpLeaveTypeId = await Seed.AddLeaveTypeAsync(_catchUpOrg, "B17 Catch-up Leave");
        await Seed.AddLeavePolicyRuleAsync(_catchUpOrg, _catchUpLeaveTypeId, AccrualRate);
        await Seed.AddLeaveBalanceAsync(await Seed.AddEmployeeAsync(_catchUpOrg, "CY"), _catchUpOrg, _catchUpLeaveTypeId, 0m);

        _backfillOrg = await Seed.AddOrganizationAsync("B17 Backfill Org");
        var backfillLeaveType = await Seed.AddLeaveTypeAsync(_backfillOrg, "B17 Backfill Leave");
        _backfillNormalBalanceId = await Seed.AddLeaveBalanceAsync(await Seed.AddEmployeeAsync(_backfillOrg, "BN"), _backfillOrg, backfillLeaveType, 5m);
        _backfillFlaggedBalanceId = await AddDoubledBalanceAsync(await Seed.AddEmployeeAsync(_backfillOrg, "BD"), _backfillOrg, backfillLeaveType);

        _backfillClashOrg = await Seed.AddOrganizationAsync("B17 Backfill Clash Org");
        var backfillClashLeaveType = await Seed.AddLeaveTypeAsync(_backfillClashOrg, "B17 Backfill Clash Leave");
        _backfillClashBalanceId = await Seed.AddLeaveBalanceAsync(await Seed.AddEmployeeAsync(_backfillClashOrg, "BC"), _backfillClashOrg, backfillClashLeaveType, 7m);
    }

    [TearDown]
    public void DisarmBarrier() => Barrier.Disarm();

    [Test]
    public async Task L_S1_AfterMigration_TheLedgerTableIndexesConstraintsTriggerAndRunFlagExist()
    {
        var indexes = await QueryStringsAsync(
            "SELECT i.name + '|' + CAST(CAST(i.is_unique AS int) AS varchar(1)) + '|' + CAST(CAST(i.has_filter AS int) AS varchar(1)) " +
            "FROM sys.indexes i WHERE i.object_id = OBJECT_ID(N'[org].[LeaveLedgerEntries]') AND i.is_primary_key = 0 AND i.name IS NOT NULL ORDER BY i.name");
        var checks = await QueryStringsAsync(
            "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'[org].[LeaveLedgerEntries]') ORDER BY name");
        var triggers = await QueryStringsAsync(
            "SELECT t.name + '|' + CAST(CAST(t.is_instead_of_trigger AS int) AS varchar(1)) + '|' + CAST(CAST(t.is_disabled AS int) AS varchar(1)) " +
            "FROM sys.triggers t WHERE t.parent_id = OBJECT_ID(N'[org].[LeaveLedgerEntries]')");
        var triggerEvents = await QueryStringsAsync(
            "SELECT e.type_desc FROM sys.trigger_events e JOIN sys.triggers t ON t.object_id = e.object_id " +
            "WHERE t.parent_id = OBJECT_ID(N'[org].[LeaveLedgerEntries]') ORDER BY e.type_desc");
        var runFlag = await QueryStringsAsync(
            "SELECT ty.name + '|' + CAST(CAST(c.is_nullable AS int) AS varchar(1)) + '|' + ISNULL(OBJECT_DEFINITION(c.default_object_id), 'none') " +
            "FROM sys.columns c JOIN sys.types ty ON ty.user_type_id = c.user_type_id " +
            "WHERE c.object_id = OBJECT_ID(N'[org].[LeaveAccrualRuns]') AND c.name = 'RecordsLedgerEntries'");

        Assert.Multiple(() =>
        {
            Assert.That(indexes, Is.EqualTo(new[]
            {
                "IX_LeaveLedgerEntries_EmployeeId|0|0",
                "IX_LeaveLedgerEntries_LeaveAccrualRunId|0|0",
                "IX_LeaveLedgerEntries_LeaveBalanceId_EffectiveDate|0|0",
                "IX_LeaveLedgerEntries_LeaveTypeId|0|0",
                "IX_LeaveLedgerEntries_OrganizationId|0|0",
                "UX_LeaveLedgerEntries_Opening|1|1",
                "UX_LeaveLedgerEntries_Request|1|1",
                "UX_LeaveLedgerEntries_Reverses|1|1", // B19
                "UX_LeaveLedgerEntries_Run|1|1",
            }));
            Assert.That(checks, Is.EqualTo(new[]
            {
                "CK_LeaveLedgerEntries_AccrualPeriod",
                "CK_LeaveLedgerEntries_AmountSign",
                "CK_LeaveLedgerEntries_Cause",
                "CK_LeaveLedgerEntries_EntryType",
                "CK_LeaveLedgerEntries_Reason", // B19
                "CK_LeaveLedgerEntries_Reversal", // B19
            }));
            Assert.That(triggers, Is.EqualTo(new[] { "TR_LeaveLedgerEntries_AppendOnly|1|0" }), "enabled INSTEAD OF trigger");
            Assert.That(triggerEvents, Is.EqualTo(new[] { "DELETE", "UPDATE" }));
            Assert.That(runFlag, Has.Count.EqualTo(1));
            Assert.That(runFlag[0], Does.StartWith("bit|0|"), "bit, not null");
            Assert.That(runFlag[0].Split('|')[2], Does.Contain("0"), "has a default of 0");
            Assert.That(runFlag[0].Split('|')[2], Does.Not.Contain("1"), "defaults to 0");
        });
    }

    [Test]
    public async Task L_S2_UpdateOrDeleteOfAnEntry_FailsWith51017_AndTheRowIsUnchanged()
    {
        var opening = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking()
            .SingleAsync(x => x.LeaveBalanceId == _schemaBalanceId && x.EntryType == LeaveLedgerEntryType.Opening));

        var update = Assert.ThrowsAsync<SqlException>(() =>
            ExecuteAsync("UPDATE [org].[LeaveLedgerEntries] SET [Amount] = [Amount] + 1 WHERE [Id] = @id", opening.Id));
        var delete = Assert.ThrowsAsync<SqlException>(() =>
            ExecuteAsync("DELETE FROM [org].[LeaveLedgerEntries] WHERE [Id] = @id", opening.Id));

        var after = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking().SingleAsync(x => x.Id == opening.Id));
        Assert.Multiple(() =>
        {
            Assert.That(update!.Number, Is.EqualTo(51017), "UPDATE");
            Assert.That(update.Message, Does.Contain("cannot be changed or deleted"));
            Assert.That(delete!.Number, Is.EqualTo(51017), "DELETE");
            Assert.That(after.Amount, Is.EqualTo(opening.Amount), "unchanged");
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _schemaOrg.Id);
    }

    [Test]
    public async Task L_S3_DuplicateAndWronglyShapedEntries_AreRefused()
    {
        var run = new LeaveAccrualRun
        {
            OrganizationId = _schemaOrg.Id,
            LeaveTypeId = _schemaLeaveTypeId,
            RunKind = LeaveAccrualRunKind.Accrual,
            AccrualFrequency = AccrualFrequency.Monthly,
            PeriodStartDate = Day(2026, 10, 1),
            PeriodEndDate = Day(2026, 10, 31),
            AsOfDate = Day(2026, 10, 31),
            CompletedAtUtc = DateTime.UtcNow,
            RecordsLedgerEntries = true,
        };
        await Factory.ChangeDatabaseAsync(db =>
        {
            db.LeaveAccrualRuns.Add(run);
            return Task.CompletedTask;
        });

        // Valid entries that net to 0, so the balance (stored 0) still matches.
        await AddEntriesAsync(
            Entry(_constraintBalanceId, LeaveLedgerEntryType.Opening, 0m),
            Entry(_constraintBalanceId, LeaveLedgerEntryType.Taken, -1m, requestId: _constraintRequestId),
            Entry(_constraintBalanceId, LeaveLedgerEntryType.Refund, 1m, requestId: _constraintRequestId),
            Entry(_constraintBalanceId, LeaveLedgerEntryType.Accrual, 1m, runId: run.Id, period: true),
            Entry(_constraintBalanceId, LeaveLedgerEntryType.Forfeit, -1m, runId: run.Id));

        var secondOpening = await RefusedAsync(Entry(_constraintBalanceId, LeaveLedgerEntryType.Opening, 0m));
        var secondTaken = await RefusedAsync(Entry(_constraintBalanceId, LeaveLedgerEntryType.Taken, -1m, requestId: _constraintRequestId));
        var secondAccrual = await RefusedAsync(Entry(_constraintBalanceId, LeaveLedgerEntryType.Accrual, 1m, runId: run.Id, period: true));
        var positiveTaken = await RefusedAsync(Entry(_constraintBalanceId, LeaveLedgerEntryType.Taken, 1m, requestId: _constraintRequest2Id));
        var accrualWithoutRun = await RefusedAsync(Entry(_constraintBalanceId, LeaveLedgerEntryType.Accrual, 1m, period: true));
        var openingWithRequest = await RefusedAsync(Entry(_constraintBalance2Id, LeaveLedgerEntryType.Opening, 0m, requestId: _constraintRequest2Id));

        Assert.Multiple(() =>
        {
            Assert.That(secondOpening, Does.Contain("UX_LeaveLedgerEntries_Opening"), "second opening");
            Assert.That(secondTaken, Does.Contain("UX_LeaveLedgerEntries_Request"), "second Taken for the request");
            Assert.That(secondAccrual, Does.Contain("UX_LeaveLedgerEntries_Run"), "second accrual for the balance and run");
            Assert.That(positiveTaken, Does.Contain("CK_LeaveLedgerEntries_AmountSign"), "Taken with a positive amount");
            Assert.That(accrualWithoutRun, Does.Contain("CK_LeaveLedgerEntries_Cause"), "accrual with no run");
            Assert.That(openingWithRequest, Does.Contain("CK_LeaveLedgerEntries_Cause"), "opening with a request id");
        });

        Assert.That(
            await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x => x.LeaveBalanceId == _constraintBalanceId)),
            Is.EqualTo(5),
            "only the valid entries were saved");
        await LedgerAssert.MatchesBalancesAsync(Factory, _schemaOrg.Id);
    }

    [Test]
    public async Task L_S4_ApproveWhileTheBalanceClashes_Returns409_AndSavesNoTakenEntry_ThenApproves()
    {
        var before = await BalanceAsync(_approveBalanceId);
        Clash.ArmBalanceTouch(_approveBalanceId);

        var path = $"/api/LeaveRequests/{_approveRequestId}/approve";
        var manager = TestUsers.Manager(_manager);
        var body = await ExpectStatusAsync(manager, HttpMethod.Post, path, HttpStatusCode.Conflict, new ApproveLeaveRequestRequestModel());

        var afterClash = await BalanceAsync(_approveBalanceId);
        var statusAfterClash = (await RequestAsync(_approveRequestId)).Status;
        var entriesAfterClash = await RequestEntryCountAsync(_approveRequestId);
        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.Target<LeaveBalance>(_approveBalanceId)), "the clash ran");
            Assert.That(ParseJson(body, manager, HttpMethod.Post, path).GetProperty("message").GetString(),
                Is.EqualTo(LeaveApprovalMessages.BalanceConcurrencyConflict));
            Assert.That(statusAfterClash, Is.EqualTo(LeaveRequestStatus.Pending), "still pending");
            Assert.That(entriesAfterClash, Is.EqualTo(0), "no Taken entry");
            Assert.That(afterClash.UsedAmount, Is.EqualTo(before.UsedAmount), "no deduction");
            Assert.That(afterClash.RowVersion, Is.Not.EqualTo(before.RowVersion), "the clash's change is kept");
        });

        await ExpectStatusAsync(manager, HttpMethod.Post, path, HttpStatusCode.OK, new ApproveLeaveRequestRequestModel());

        var taken = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking()
            .Where(x => x.LeaveRequestId == _approveRequestId).ToListAsync());
        Assert.Multiple(() =>
        {
            Assert.That(taken, Has.Count.EqualTo(1));
            Assert.That(taken[0].EntryType, Is.EqualTo(LeaveLedgerEntryType.Taken));
            Assert.That(taken[0].Amount, Is.EqualTo(-1m));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _approvalOrg.Id);
    }

    [Test]
    public async Task L_S5_CancelWhileTheBalanceClashes_Returns409_AndSavesNoRefund()
    {
        var manager = TestUsers.Manager(_manager);
        await ExpectStatusAsync(manager, HttpMethod.Post, $"/api/LeaveRequests/{_cancelRequestId}/approve", HttpStatusCode.OK, new ApproveLeaveRequestRequestModel());
        Clash.ArmBalanceTouch(_cancelBalanceId);

        var path = $"/api/LeaveRequests/{_cancelRequestId}/cancel";
        var employee = TestUsers.Employee(_cancelEmployee);
        await ExpectStatusAsync(employee, HttpMethod.Post, path, HttpStatusCode.Conflict);

        var entries = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking()
            .Where(x => x.LeaveRequestId == _cancelRequestId).Select(x => x.EntryType).ToListAsync());
        var statusAfterClash = (await RequestAsync(_cancelRequestId)).Status;
        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.Target<LeaveBalance>(_cancelBalanceId)), "the clash ran");
            Assert.That(statusAfterClash, Is.EqualTo(LeaveRequestStatus.Approved), "still approved");
            Assert.That(entries, Is.EqualTo(new[] { LeaveLedgerEntryType.Taken }), "the Taken only, no Refund");
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _approvalOrg.Id);
    }

    [Test]
    public async Task L_S6_AccrualWhileABalanceClashes_Returns409_SavesNoEntries_ThenAccruesOnce()
    {
        Clash.ArmBalanceTouch(_accrualClashBalanceId);

        var json = await RunAccrualAsync(_accrualOrg, AsOf, HttpStatusCode.Conflict);
        var entriesAfterClash = await EntryCountAsync(_accrualOrg.Id, LeaveLedgerEntryType.Accrual);
        var runsAfterClash = await RunCountAsync(_accrualOrg.Id);

        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.Target<LeaveBalance>(_accrualClashBalanceId)), "the clash ran");
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo(LeaveAccrualMessages.BalanceConflict));
            Assert.That(entriesAfterClash, Is.EqualTo(0), "no entries");
            Assert.That(runsAfterClash, Is.EqualTo(0), "no run record");
        });

        var rerun = await RunAccrualAsync(_accrualOrg, AsOf, HttpStatusCode.OK);
        var entries = await EntryCountAsync(_accrualOrg.Id, LeaveLedgerEntryType.Accrual);
        var runs = await RunCountAsync(_accrualOrg.Id);

        Assert.Multiple(() =>
        {
            Assert.That(rerun.GetProperty("alreadyAccrued").GetBoolean(), Is.False);
            Assert.That(entries, Is.EqualTo(2), "one per employee");
            Assert.That(runs, Is.EqualTo(1));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _accrualOrg.Id);
    }

    [Test]
    public async Task L_S7_YearResetWhileABalanceClashes_Returns409_SavesNoEntries_ThenWritesE11()
    {
        Clash.ArmBalanceTouch(_resetBalanceId);

        var json = await RunResetAsync(_resetOrg, HttpStatusCode.Conflict);
        var resetEntriesAfterClash = (await EntriesAsync(_resetBalanceId)).Count(x => x.Source == LeaveLedgerSource.YearReset);

        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.Target<LeaveBalance>(_resetBalanceId)), "the clash ran");
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo(LeaveAccrualMessages.BalanceConflict));
            Assert.That(resetEntriesAfterClash, Is.EqualTo(0), "no entries");
        });

        await RunResetAsync(_resetOrg, HttpStatusCode.OK);

        var reset = (await EntriesAsync(_resetBalanceId)).Where(x => x.Source == LeaveLedgerSource.YearReset).ToList();
        Assert.That(reset.Select(x => (x.EntryType, x.Amount)), Is.EquivalentTo(new[]
        {
            (LeaveLedgerEntryType.Forfeit, -5m),
            (LeaveLedgerEntryType.YearEndClose, -10m),
            (LeaveLedgerEntryType.CarryForward, 10m),
        }));
        await LedgerAssert.MatchesBalancesAsync(Factory, _resetOrg.Id);
    }

    [Test]
    public async Task L_S8_TwoCatchUpsAtTheSameMoment_OneIs409_AndExactlyOneEntryIsSaved()
    {
        // November is accrued by a ledger-era run; then X is entered (no November entry, so a catch-up is due).
        await RunAccrualAsync(_catchUpOrg, AsOf, HttpStatusCode.OK);
        var novemberRunId = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .Where(x => x.OrganizationId == _catchUpOrg.Id && x.RunKind == LeaveAccrualRunKind.Accrual)
            .Select(x => x.Id)
            .SingleAsync());
        var x = await Seed.AddEmployeeAsync(_catchUpOrg, "CX");
        var xBalanceId = await Seed.AddLeaveBalanceAsync(x, _catchUpOrg, _catchUpLeaveTypeId, 0m);

        // Another catch-up for X saves the same entry first.
        Clash.ArmLedgerAccrualInsert(xBalanceId, novemberRunId, AccrualRate);
        var json = await RunAccrualAsync(_catchUpOrg, AsOf, HttpStatusCode.Conflict);
        var entriesAfterClash = await EntriesAsync(xBalanceId);

        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.LedgerAccrualTarget(xBalanceId, novemberRunId)), "the clash ran");
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo(LeaveAccrualMessages.BalanceConflict));
            Assert.That(entriesAfterClash, Has.Count.EqualTo(1), "only the other catch-up's entry");
        });

        var rerun = await RunAccrualAsync(_catchUpOrg, AsOf, HttpStatusCode.OK);

        var entries = await EntriesAsync(xBalanceId);
        Assert.Multiple(() =>
        {
            Assert.That(rerun.GetProperty("employeesCaughtUp").GetInt32(), Is.EqualTo(0), "already caught up");
            Assert.That(entries, Has.Count.EqualTo(1), "exactly one entry");
            Assert.That(entries[0].LeaveAccrualRunId, Is.EqualTo(novemberRunId));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _catchUpOrg.Id);
    }

    [Test]
    public async Task L_S9_TwoApprovalsOnTheSameBalanceAtOnce_OneIs409_AndOneTakenEntryIsSaved()
    {
        var manager = TestUsers.Manager(_manager);
        Barrier.Arm(_raceBalanceId, parties: 2);

        var results = await Task.WhenAll(
            SendAsync(manager, HttpMethod.Post, $"/api/LeaveRequests/{_raceRequest1Id}/approve", new ApproveLeaveRequestRequestModel()),
            SendAsync(manager, HttpMethod.Post, $"/api/LeaveRequests/{_raceRequest2Id}/approve", new ApproveLeaveRequestRequestModel()));

        var statuses = results.Select(r => r.Status).OrderBy(s => (int)s).ToArray();
        var taken = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking()
            .CountAsync(e => e.LeaveBalanceId == _raceBalanceId && e.EntryType == LeaveLedgerEntryType.Taken));
        var approved = await Factory.QueryDatabaseAsync(db => db.LeaveRequests.AsNoTracking()
            .CountAsync(r => (r.Id == _raceRequest1Id || r.Id == _raceRequest2Id) && r.Status == LeaveRequestStatus.Approved));
        Assert.Multiple(() =>
        {
            Assert.That(Barrier.Arrived, Is.EqualTo(2), "both saves were held until both had read the balance");
            Assert.That(statuses, Is.EqualTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }),
                string.Join(" | ", results.Select(r => $"{(int)r.Status}: {r.Body}")));
            Assert.That(taken, Is.EqualTo(1), "exactly one Taken entry");
            Assert.That(approved, Is.EqualTo(1), "exactly one approval");
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _approvalOrg.Id);
    }

    [Test]
    public async Task L_S10_BackfillTwice_WritesOpeningsOnce_HoldsTheFlaggedBalance_ThenAcceptsIt()
    {
        var first = await BackfillAsync(_backfillOrg.Id, dryRun: false, accepted: [], HttpStatusCode.OK);
        var second = await BackfillAsync(_backfillOrg.Id, dryRun: false, accepted: [], HttpStatusCode.OK);
        var normalEntries = await EntriesAsync(_backfillNormalBalanceId);
        var flaggedEntries = await EntriesAsync(_backfillFlaggedBalanceId);

        Assert.Multiple(() =>
        {
            Assert.That(first.GetProperty("openingEntriesCreated").GetInt32(), Is.EqualTo(1));
            Assert.That(FlaggedIds(first, "flaggedSkipped"), Is.EqualTo(new[] { _backfillFlaggedBalanceId }));
            Assert.That(second.GetProperty("openingEntriesCreated").GetInt32(), Is.EqualTo(0));
            Assert.That(second.GetProperty("alreadyHadOpening").GetInt32(), Is.EqualTo(1));
            Assert.That(FlaggedIds(second, "flaggedSkipped"), Is.EqualTo(new[] { _backfillFlaggedBalanceId }));
            Assert.That(normalEntries.Single().Amount, Is.EqualTo(5m));
            Assert.That(flaggedEntries, Is.Empty);
        });

        var accepted = await BackfillAsync(_backfillOrg.Id, dryRun: false, accepted: [_backfillFlaggedBalanceId], HttpStatusCode.OK);
        var flaggedOpening = (await EntriesAsync(_backfillFlaggedBalanceId)).Single();

        Assert.Multiple(() =>
        {
            Assert.That(accepted.GetProperty("openingEntriesCreated").GetInt32(), Is.EqualTo(1));
            Assert.That(accepted.GetProperty("consistencyAfter").GetProperty("balancesWithDifference").GetInt32(), Is.EqualTo(0));
            Assert.That(flaggedOpening.Amount, Is.EqualTo(23m));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _backfillOrg.Id);
    }

    [Test]
    public async Task L_S11_BackfillWhileABalanceClashes_Returns409_SavesNothing_ThenWorks()
    {
        Clash.ArmBalanceTouch(_backfillClashBalanceId);

        var json = await BackfillAsync(_backfillClashOrg.Id, dryRun: false, accepted: [], HttpStatusCode.Conflict);
        var entriesAfterClash = await EntriesAsync(_backfillClashBalanceId);

        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.Target<LeaveBalance>(_backfillClashBalanceId)), "the clash ran");
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo(LeaveLedgerMessages.BackfillConflict));
            Assert.That(entriesAfterClash, Is.Empty, "nothing saved");
        });

        var rerun = await BackfillAsync(_backfillClashOrg.Id, dryRun: false, accepted: [], HttpStatusCode.OK);

        Assert.That(rerun.GetProperty("openingEntriesCreated").GetInt32(), Is.EqualTo(1));
        Assert.That((await EntriesAsync(_backfillClashBalanceId)).Single().Amount, Is.EqualTo(7m));
        await LedgerAssert.MatchesBalancesAsync(Factory, _backfillClashOrg.Id);
    }

    [Test]
    public async Task L_S12_ARunInsertedByTheB12BackfillScript_IsNotALedgerRun_AndIsNeverCaughtUp()
    {
        // The column list of docs/leave-accrual-runs-backfill.md step 2 (no RecordsLedgerEntries): October 2026.
        await ExecuteAsync(
            "INSERT INTO [org].[LeaveAccrualRuns] ([OrganizationId], [LeaveTypeId], [RunKind], [AccrualFrequency], [LeavePolicyRuleId], " +
            "[PeriodStartDate], [PeriodEndDate], [AsOfDate], [EmployeesProcessed], [BalancesCreated], [BalancesUpdated], [CompletedAtUtc], [CompletedByUserId]) " +
            "VALUES (@organizationId, @leaveTypeId, 1, 1, NULL, '2026-10-01', '2026-10-31', '2026-10-31', 0, 0, 0, SYSUTCDATETIME(), NULL)",
            parameters:
            [
                new SqlParameter("@organizationId", System.Data.SqlDbType.Int) { Value = _flagOrg.Id },
                new SqlParameter("@leaveTypeId", System.Data.SqlDbType.Int) { Value = _flagLeaveTypeId },
            ]);
        var flag = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .Where(x => x.OrganizationId == _flagOrg.Id && x.PeriodStartDate == Day(2026, 10, 1))
            .Select(x => x.RecordsLedgerEntries)
            .SingleAsync());

        var json = await RunAccrualAsync(_flagOrg, AsOf, HttpStatusCode.OK);

        var accruals = (await EntriesAsync(_flagBalanceId)).Where(x => x.EntryType == LeaveLedgerEntryType.Accrual).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(flag, Is.False, "the column default (0)");
            Assert.That(json.GetProperty("employeesCaughtUp").GetInt32(), Is.EqualTo(0));
            Assert.That(accruals, Has.Count.EqualTo(1), "November only");
            Assert.That(accruals[0].PeriodStartDate, Is.EqualTo(Day(2026, 11, 1)));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _flagOrg.Id);
    }

    // ---------- Helpers ----------

    private static DateTime Day(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static int[] FlaggedIds(JsonElement result, string property)
        => result.GetProperty(property).EnumerateArray().Select(x => x.GetProperty("balanceId").GetInt32()).ToArray();

    private async Task<JsonElement> RunAccrualAsync(SeededOrganization organization, DateTime asOf, HttpStatusCode expected)
    {
        const string path = "/api/LeaveOperations/accrual/run";
        var admin = TestUsers.Admin;
        var body = await ExpectStatusAsync(admin, HttpMethod.Post, path, expected, new RunLeaveAccrualRequestModel
        {
            OrganizationId = organization.Id,
            AsOfUtc = asOf,
        });
        return ParseJson(body, admin, HttpMethod.Post, path);
    }

    private async Task<JsonElement> RunResetAsync(SeededOrganization organization, HttpStatusCode expected)
    {
        const string path = "/api/LeaveOperations/year-reset/run";
        var admin = TestUsers.Admin;
        var body = await ExpectStatusAsync(admin, HttpMethod.Post, path, expected, new RunLeaveYearResetRequestModel
        {
            OrganizationId = organization.Id,
            LeaveYearStartDateUtc = LeaveYearStart,
        });
        return ParseJson(body, admin, HttpMethod.Post, path);
    }

    private async Task<JsonElement> BackfillAsync(int? organizationId, bool dryRun, List<int> accepted, HttpStatusCode expected)
    {
        const string path = "/api/LeaveLedger/backfill";
        var admin = TestUsers.Admin;
        var body = await ExpectStatusAsync(admin, HttpMethod.Post, path, expected, new LeaveLedgerBackfillRequestModel
        {
            OrganizationId = organizationId,
            DryRun = dryRun,
            AcceptFlaggedBalanceIds = accepted,
        });
        return ParseJson(body, admin, HttpMethod.Post, path);
    }

    /// <summary>Sends without asserting the status (for the race, where either request may win).</summary>
    private async Task<(HttpStatusCode Status, string Body)> SendAsync(TestUser user, HttpMethod method, string path, object body)
    {
        using var client = Factory.CreateClientAs(user);
        using var request = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(body, body.GetType(), options: ApiJson),
        };
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private Task<LeaveBalance> BalanceAsync(int balanceId)
        => Factory.QueryDatabaseAsync(db => db.LeaveBalances.AsNoTracking().SingleAsync(b => b.Id == balanceId));

    private Task<LeaveRequest> RequestAsync(int requestId)
        => Factory.QueryDatabaseAsync(db => db.LeaveRequests.AsNoTracking().SingleAsync(r => r.Id == requestId));

    private Task<List<LeaveLedgerEntry>> EntriesAsync(int balanceId)
        => Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking()
            .Where(x => x.LeaveBalanceId == balanceId)
            .OrderBy(x => x.Id)
            .ToListAsync());

    private Task<int> RequestEntryCountAsync(int requestId)
        => Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x => x.LeaveRequestId == requestId));

    private Task<int> EntryCountAsync(int organizationId, LeaveLedgerEntryType type)
        => Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x => x.OrganizationId == organizationId && x.EntryType == type));

    private Task<int> RunCountAsync(int organizationId)
        => Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.CountAsync(r => r.OrganizationId == organizationId && r.RunKind == LeaveAccrualRunKind.Accrual));

    /// <summary>A balance with the old reset's doubling fingerprint: opening 10 = carry 10, accrued 4, used 1 (E16).</summary>
    private async Task<int> AddDoubledBalanceAsync(SeededEmployee employee, SeededOrganization organization, int leaveTypeId)
    {
        var now = DateTime.UtcNow;
        var balance = new LeaveBalance
        {
            OrganizationId = organization.Id,
            EmployeeId = employee.EmployeeId,
            LeaveTypeId = leaveTypeId,
            OpeningBalance = 10m,
            AccruedAmount = 4m,
            UsedAmount = 1m,
            CarryForwardAmount = 10m,
            BalanceAsOfUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        await Factory.ChangeDatabaseAsync(db =>
        {
            db.LeaveBalances.Add(balance);
            return Task.CompletedTask;
        });
        return balance.Id;
    }

    private LeaveLedgerEntry Entry(
        int balanceId,
        LeaveLedgerEntryType type,
        decimal amount,
        int? requestId = null,
        int? runId = null,
        bool period = false)
        => new()
        {
            OrganizationId = _schemaOrg.Id,
            LeaveBalanceId = balanceId,
            EmployeeId = 0, // filled from the balance by AddEntriesAsync / RefusedAsync
            LeaveTypeId = _schemaLeaveTypeId,
            EntryType = type,
            Amount = amount,
            EffectiveDate = Day(2026, 12, 1),
            RecordedAtUtc = DateTime.UtcNow,
            Source = LeaveLedgerSource.Backfill,
            LeaveRequestId = requestId,
            LeaveAccrualRunId = runId,
            PeriodStartDate = period ? Day(2026, 10, 1) : null,
            PeriodEndDate = period ? Day(2026, 10, 31) : null,
        };

    private Task AddEntriesAsync(params LeaveLedgerEntry[] entries)
        => Factory.ChangeDatabaseAsync(async db =>
        {
            foreach (var entry in entries)
            {
                entry.EmployeeId = await db.LeaveBalances.Where(b => b.Id == entry.LeaveBalanceId).Select(b => b.EmployeeId).SingleAsync();
                db.LeaveLedgerEntries.Add(entry);
            }
        });

    /// <summary>Saves one entry that must be refused; returns the database's message (which names the index or constraint).</summary>
    private async Task<string> RefusedAsync(LeaveLedgerEntry entry)
    {
        try
        {
            await AddEntriesAsync(entry);
        }
        catch (DbUpdateException ex)
        {
            return ex.InnerException?.Message ?? ex.Message;
        }

        Assert.Fail($"A {entry.EntryType} entry of {entry.Amount} for balance {entry.LeaveBalanceId} was saved, but it should have been refused.");
        return string.Empty;
    }

    private async Task<List<string>> QueryStringsAsync(string sql)
    {
        var rows = new List<string>();
        await using var connection = new SqlConnection(AppConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            rows.Add(reader.GetString(0));
        return rows;
    }

    private Task ExecuteAsync(string sql, long id)
        => ExecuteAsync(sql, [new SqlParameter("@id", System.Data.SqlDbType.BigInt) { Value = id }]);

    private async Task ExecuteAsync(string sql, SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(AppConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync();
    }
}
