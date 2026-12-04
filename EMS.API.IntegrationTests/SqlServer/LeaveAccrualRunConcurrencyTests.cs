using System.Net;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// B12 S1 to S9 on a real SQL Server: the filtered unique indexes and check constraints of <c>org.LeaveAccrualRuns</c>,
/// and <c>LeaveBalance.RowVersion</c> clash protection for approval, cancellation, accrual and year reset (InMemory
/// checks none of these). Clashes come from the one-shot <see cref="OneShotClashInterceptor"/>. Each case has its own
/// organisation or rows, so no case depends on another.
/// </summary>
public sealed class LeaveAccrualRunConcurrencyTests : SqlServerTestFixture
{
    private const decimal OpeningDays = 10m;
    private const decimal AccrualRate = 2m;

    private static readonly DateTime AsOf = new(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime NovemberStart = new(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime NovemberEnd = new(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime LeaveYearStart = new(2027, 7, 1, 0, 0, 0, DateTimeKind.Utc);

    private OneShotClashInterceptor? _clash;

    private SeededOrganization _indexOrg = null!;
    private int _indexLeaveTypeId;

    private SeededEmployee _manager = null!;
    private SeededEmployee _approveEmployee = null!;
    private int _approveBalanceId;
    private int _approveRequestId;
    private SeededEmployee _cancelEmployee = null!;
    private int _cancelBalanceId;
    private int _cancelRequestId;

    private SeededOrganization _accrualClashOrg = null!;
    private int _accrualClashLeaveTypeId;
    private int _accrualClashBalanceId;
    private int _accrualOtherBalanceId;

    private SeededOrganization _runCollisionOrg = null!;
    private int _runCollisionLeaveTypeId;
    private int _runCollisionBalanceId;

    private SeededOrganization _resetClashOrg = null!;
    private int _resetClashBalanceId;

    private int _rowVersionBalanceId;

    private OneShotClashInterceptor Clash
        => _clash ?? throw new InvalidOperationException("The clash interceptor was not created.");

    protected override IReadOnlyList<IInterceptor> CreateAppInterceptors(string appConnectionString)
    {
        _clash = new OneShotClashInterceptor(appConnectionString);
        return [_clash];
    }

    [OneTimeSetUp]
    public async Task SeedAsync()
    {
        // S1 to S3 and S9.
        _indexOrg = await Seed.AddOrganizationAsync("B12 Index Org");
        _indexLeaveTypeId = await Seed.AddLeaveTypeAsync(_indexOrg, "B12 Index Leave");
        var rowVersionEmployee = await Seed.AddEmployeeAsync(_indexOrg, "RV");
        _rowVersionBalanceId = await Seed.AddLeaveBalanceAsync(rowVersionEmployee, _indexOrg, _indexLeaveTypeId, OpeningDays);

        // S4 and S8: approval and cancellation through the API (manager M has manager.team; P and Q report to M).
        var leaveOrg = await Seed.AddOrganizationAsync("B12 Approval Org");
        await Seed.GrantMenuAsync(TestSeed.ManagerRoleKey, TestSeed.ManagerTeamMenuKey);
        _manager = await Seed.AddEmployeeAsync(leaveOrg, "M");
        _approveEmployee = await Seed.AddEmployeeAsync(leaveOrg, "P", _manager);
        _cancelEmployee = await Seed.AddEmployeeAsync(leaveOrg, "Q", _manager);
        var leaveType = await Seed.AddLeaveTypeAsync(leaveOrg, "B12 Approval Leave");
        _approveBalanceId = await Seed.AddLeaveBalanceAsync(_approveEmployee, leaveOrg, leaveType, OpeningDays);
        _cancelBalanceId = await Seed.AddLeaveBalanceAsync(_cancelEmployee, leaveOrg, leaveType, OpeningDays);
        var day = new DateTime(2027, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        _approveRequestId = await Seed.AddPendingLeaveRequestAsync(_approveEmployee, leaveOrg, leaveType, day);
        _cancelRequestId = await Seed.AddPendingLeaveRequestAsync(_cancelEmployee, leaveOrg, leaveType, day);

        // S5: accrual meets a balance clash on one of two employees.
        _accrualClashOrg = await Seed.AddOrganizationAsync("B12 Accrual Clash Org");
        _accrualClashLeaveTypeId = await Seed.AddLeaveTypeAsync(_accrualClashOrg, "B12 Accrual Clash Leave");
        await Seed.AddLeavePolicyRuleAsync(_accrualClashOrg, _accrualClashLeaveTypeId, AccrualRate);
        var clashEmployee = await Seed.AddEmployeeAsync(_accrualClashOrg, "AC");
        var otherEmployee = await Seed.AddEmployeeAsync(_accrualClashOrg, "AO");
        _accrualClashBalanceId = await Seed.AddLeaveBalanceAsync(clashEmployee, _accrualClashOrg, _accrualClashLeaveTypeId, OpeningDays);
        _accrualOtherBalanceId = await Seed.AddLeaveBalanceAsync(otherEmployee, _accrualClashOrg, _accrualClashLeaveTypeId, OpeningDays);

        // S6: accrual meets another run's record for the same period.
        _runCollisionOrg = await Seed.AddOrganizationAsync("B12 Run Collision Org");
        _runCollisionLeaveTypeId = await Seed.AddLeaveTypeAsync(_runCollisionOrg, "B12 Run Collision Leave");
        await Seed.AddLeavePolicyRuleAsync(_runCollisionOrg, _runCollisionLeaveTypeId, AccrualRate);
        var collisionEmployee = await Seed.AddEmployeeAsync(_runCollisionOrg, "RC");
        _runCollisionBalanceId = await Seed.AddLeaveBalanceAsync(collisionEmployee, _runCollisionOrg, _runCollisionLeaveTypeId, OpeningDays);

        // S7: year reset meets a balance clash.
        _resetClashOrg = await Seed.AddOrganizationAsync("B12 Reset Clash Org");
        var resetLeaveType = await Seed.AddLeaveTypeAsync(_resetClashOrg, "B12 Reset Clash Leave");
        var resetEmployee = await Seed.AddEmployeeAsync(_resetClashOrg, "YR");
        _resetClashBalanceId = await Seed.AddLeaveBalanceAsync(resetEmployee, _resetClashOrg, resetLeaveType, OpeningDays);
    }

    [Test]
    public async Task S1_SecondAccrualRecordForTheSamePeriod_IsRejectedByTheUniqueIndex()
    {
        await Factory.ChangeDatabaseAsync(db =>
        {
            db.LeaveAccrualRuns.Add(AccrualRun(_indexOrg.Id, _indexLeaveTypeId, NovemberStart, NovemberEnd));
            return Task.CompletedTask;
        });

        var ex = Assert.ThrowsAsync<DbUpdateException>(() => Factory.ChangeDatabaseAsync(db =>
        {
            db.LeaveAccrualRuns.Add(AccrualRun(_indexOrg.Id, _indexLeaveTypeId, NovemberStart, NovemberEnd));
            return Task.CompletedTask;
        }));

        Assert.That(ex!.InnerException?.Message, Does.Contain("UX_LeaveAccrualRuns_Accrual_Period"));
        Assert.That(await RunCountAsync(_indexOrg.Id, LeaveAccrualRunKind.Accrual, NovemberStart), Is.EqualTo(1));
    }

    [Test]
    public async Task S2_SecondYearResetRecordForTheSameStart_IsRejected_EvenWithNoLeaveType()
    {
        await Factory.ChangeDatabaseAsync(db =>
        {
            db.LeaveAccrualRuns.Add(YearResetRun(_indexOrg.Id, LeaveYearStart));
            return Task.CompletedTask;
        });

        var ex = Assert.ThrowsAsync<DbUpdateException>(() => Factory.ChangeDatabaseAsync(db =>
        {
            db.LeaveAccrualRuns.Add(YearResetRun(_indexOrg.Id, LeaveYearStart));
            return Task.CompletedTask;
        }));

        Assert.That(ex!.InnerException?.Message, Does.Contain("UX_LeaveAccrualRuns_YearReset_Period"));
        Assert.That(await RunCountAsync(_indexOrg.Id, LeaveAccrualRunKind.YearReset, LeaveYearStart), Is.EqualTo(1));
    }

    [Test]
    public void S3_KindAndLeaveTypeMustMatch_CheckConstraint()
    {
        var accrualWithoutType = AccrualRun(_indexOrg.Id, _indexLeaveTypeId, new DateTime(2026, 3, 1), new DateTime(2026, 3, 31));
        accrualWithoutType.LeaveTypeId = null;
        var resetWithType = YearResetRun(_indexOrg.Id, new DateTime(2030, 7, 1));
        resetWithType.LeaveTypeId = _indexLeaveTypeId;

        var first = Assert.ThrowsAsync<DbUpdateException>(() => Factory.ChangeDatabaseAsync(db =>
        {
            db.LeaveAccrualRuns.Add(accrualWithoutType);
            return Task.CompletedTask;
        }));
        var second = Assert.ThrowsAsync<DbUpdateException>(() => Factory.ChangeDatabaseAsync(db =>
        {
            db.LeaveAccrualRuns.Add(resetWithType);
            return Task.CompletedTask;
        }));

        Assert.Multiple(() =>
        {
            Assert.That(first!.InnerException?.Message, Does.Contain("CK_LeaveAccrualRuns_KindLeaveType"), "accrual with no leave type");
            Assert.That(second!.InnerException?.Message, Does.Contain("CK_LeaveAccrualRuns_KindLeaveType"), "reset with a leave type");
        });
    }

    [Test]
    public async Task S4_ApproveWhileTheBalanceClashes_Returns409_ThenApprovesWithBothChanges()
    {
        var before = await BalanceAsync(_approveBalanceId);
        Clash.Arm<LeaveBalance>(_approveBalanceId);

        var path = $"/api/LeaveRequests/{_approveRequestId}/approve";
        var manager = TestUsers.Manager(_manager);
        var body = await ExpectStatusAsync(manager, HttpMethod.Post, path, HttpStatusCode.Conflict, new ApproveLeaveRequestRequestModel());
        var json = ParseJson(body, manager, HttpMethod.Post, path);

        var request = await RequestAsync(_approveRequestId);
        var afterClash = await BalanceAsync(_approveBalanceId);
        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.Target<LeaveBalance>(_approveBalanceId)), "the clash ran");
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo(LeaveApprovalMessages.BalanceConcurrencyConflict),
                BodyMessage(manager, HttpMethod.Post, path, "message", "the balance conflict message", body));
            Assert.That(request.Status, Is.EqualTo(LeaveRequestStatus.Pending), "request still pending");
            Assert.That(afterClash.UsedAmount, Is.EqualTo(before.UsedAmount), "no deduction saved");
            Assert.That(afterClash.AccruedAmount, Is.EqualTo(before.AccruedAmount + 1), "the clash's change is kept");
        });

        await ExpectStatusAsync(manager, HttpMethod.Post, path, HttpStatusCode.OK, new ApproveLeaveRequestRequestModel());

        var approved = await RequestAsync(_approveRequestId);
        var final = await BalanceAsync(_approveBalanceId);
        Assert.Multiple(() =>
        {
            Assert.That(approved.Status, Is.EqualTo(LeaveRequestStatus.Approved));
            Assert.That(final.UsedAmount, Is.EqualTo(before.UsedAmount + approved.RequestedAmount), "deduction saved");
            Assert.That(final.AccruedAmount, Is.EqualTo(before.AccruedAmount + 1), "clash still kept");
        });
    }

    [Test]
    public async Task S5_AccrualWhileABalanceClashes_Returns409_SavesNothing_ThenAccruesOnce()
    {
        var clashBefore = await BalanceAsync(_accrualClashBalanceId);
        var otherBefore = await BalanceAsync(_accrualOtherBalanceId);
        Clash.Arm<LeaveBalance>(_accrualClashBalanceId);

        var json = await RunAccrualAsync(_accrualClashOrg, HttpStatusCode.Conflict);

        var clashAfter = await BalanceAsync(_accrualClashBalanceId);
        var otherAfter = await BalanceAsync(_accrualOtherBalanceId);
        var runsAfterClash = await RunCountAsync(_accrualClashOrg.Id, LeaveAccrualRunKind.Accrual, NovemberStart);
        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.Target<LeaveBalance>(_accrualClashBalanceId)), "the clash ran");
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo(LeaveAccrualMessages.BalanceConflict));
            Assert.That(clashAfter.AccruedAmount, Is.EqualTo(clashBefore.AccruedAmount + 1), "only the clash's +1");
            Assert.That(otherAfter.AccruedAmount, Is.EqualTo(otherBefore.AccruedAmount), "no other employee accrued");
            Assert.That(runsAfterClash, Is.EqualTo(0), "no run record");
        });

        var rerun = await RunAccrualAsync(_accrualClashOrg, HttpStatusCode.OK);

        var clashFinal = await BalanceAsync(_accrualClashBalanceId);
        var otherFinal = await BalanceAsync(_accrualOtherBalanceId);
        var runs = await RunCountAsync(_accrualClashOrg.Id, LeaveAccrualRunKind.Accrual, NovemberStart);
        Assert.Multiple(() =>
        {
            Assert.That(rerun.GetProperty("alreadyAccrued").GetBoolean(), Is.False);
            Assert.That(clashFinal.AccruedAmount, Is.EqualTo(clashBefore.AccruedAmount + 1 + AccrualRate), "clash kept, accrued once");
            Assert.That(otherFinal.AccruedAmount, Is.EqualTo(otherBefore.AccruedAmount + AccrualRate), "accrued once");
            Assert.That(runs, Is.EqualTo(1), "one run record");
        });
    }

    [Test]
    public async Task S6_AccrualWhileAnotherRunRecordsTheSamePeriod_Returns409_AndSavesNothing()
    {
        var before = await BalanceAsync(_runCollisionBalanceId);
        Clash.ArmAccrualRunInsert(_runCollisionOrg.Id, _runCollisionLeaveTypeId, NovemberStart, NovemberEnd);

        var json = await RunAccrualAsync(_runCollisionOrg, HttpStatusCode.Conflict);

        var after = await BalanceAsync(_runCollisionBalanceId);
        var runs = await RunCountAsync(_runCollisionOrg.Id, LeaveAccrualRunKind.Accrual, NovemberStart);
        var ledgerEntries = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(e => e.OrganizationId == _runCollisionOrg.Id));
        Assert.Multiple(() =>
        {
            Assert.That(ledgerEntries, Is.EqualTo(0), "B17 AC 13: no ledger entries either");
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.AccrualRunTarget(_runCollisionOrg.Id, _runCollisionLeaveTypeId)), "the clash ran");
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo(LeaveAccrualMessages.AccrualRunCollision));
            Assert.That(after.AccruedAmount, Is.EqualTo(before.AccruedAmount), "balances unchanged");
            Assert.That(runs, Is.EqualTo(1), "only the clash's record");
        });
    }

    [Test]
    public async Task S7_YearResetWhileABalanceClashes_Returns409_ResetsNothing_ThenResets()
    {
        var before = await BalanceAsync(_resetClashBalanceId);
        Clash.Arm<LeaveBalance>(_resetClashBalanceId);

        var json = await RunResetAsync(HttpStatusCode.Conflict);

        var after = await BalanceAsync(_resetClashBalanceId);
        var runsAfterClash = await RunCountAsync(_resetClashOrg.Id, LeaveAccrualRunKind.YearReset, LeaveYearStart);
        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.Target<LeaveBalance>(_resetClashBalanceId)), "the clash ran");
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo(LeaveAccrualMessages.BalanceConflict));
            Assert.That(after.OpeningBalance, Is.EqualTo(before.OpeningBalance), "nothing reset");
            Assert.That(after.CarryForwardAmount, Is.EqualTo(before.CarryForwardAmount), "nothing reset");
            Assert.That(after.AccruedAmount, Is.EqualTo(before.AccruedAmount + 1), "the clash's change is kept");
            Assert.That(runsAfterClash, Is.EqualTo(0), "no run record");
        });

        var rerun = await RunResetAsync(HttpStatusCode.OK);

        var final = await BalanceAsync(_resetClashBalanceId);
        Assert.Multiple(() =>
        {
            Assert.That(rerun.GetProperty("alreadyReset").GetBoolean(), Is.False);
            Assert.That(rerun.GetProperty("balancesReset").GetInt32(), Is.EqualTo(1));
            Assert.That(final.OpeningBalance, Is.EqualTo(0m));
            Assert.That(final.AccruedAmount, Is.EqualTo(0m));
            Assert.That(final.CarryForwardAmount, Is.EqualTo(before.OpeningBalance + before.AccruedAmount + 1), "carry includes the clash's +1");
        });
    }

    [Test]
    public async Task S8_CancelApprovedLeaveWhileTheBalanceClashes_Returns409_AndStaysApproved()
    {
        var manager = TestUsers.Manager(_manager);
        await ExpectStatusAsync(manager, HttpMethod.Post, $"/api/LeaveRequests/{_cancelRequestId}/approve", HttpStatusCode.OK, new ApproveLeaveRequestRequestModel());
        var before = await BalanceAsync(_cancelBalanceId);
        Clash.Arm<LeaveBalance>(_cancelBalanceId);

        var path = $"/api/LeaveRequests/{_cancelRequestId}/cancel";
        var employee = TestUsers.Employee(_cancelEmployee);
        var body = await ExpectStatusAsync(employee, HttpMethod.Post, path, HttpStatusCode.Conflict);
        var json = ParseJson(body, employee, HttpMethod.Post, path);

        var request = await RequestAsync(_cancelRequestId);
        var after = await BalanceAsync(_cancelBalanceId);
        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.Target<LeaveBalance>(_cancelBalanceId)), "the clash ran");
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo(LeaveApprovalMessages.BalanceConcurrencyConflict),
                BodyMessage(employee, HttpMethod.Post, path, "message", "the balance conflict message", body));
            Assert.That(request.Status, Is.EqualTo(LeaveRequestStatus.Approved), "still approved");
            Assert.That(after.UsedAmount, Is.EqualTo(before.UsedAmount), "no restore saved");
            Assert.That(after.AccruedAmount, Is.EqualTo(before.AccruedAmount + 1), "the clash's change is kept");
        });
    }

    [Test]
    public async Task S9_BalanceRowVersion_IsGeneratedOnInsert_AndChangesOnUpdate()
    {
        var before = await BalanceAsync(_rowVersionBalanceId);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EMS.Domain.Database.AppDbContext>();
            var balance = await db.LeaveBalances.SingleAsync(b => b.Id == _rowVersionBalanceId);
            balance.AdjustedAmount += 1m;
            balance.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        var after = await BalanceAsync(_rowVersionBalanceId);
        Assert.Multiple(() =>
        {
            Assert.That(before.RowVersion, Is.Not.Empty, "generated on insert");
            Assert.That(after.RowVersion, Is.Not.Empty);
            Assert.That(after.RowVersion, Is.Not.EqualTo(before.RowVersion), "changes on update");
        });
    }

    private async Task<System.Text.Json.JsonElement> RunAccrualAsync(SeededOrganization organization, HttpStatusCode expected)
    {
        const string path = "/api/LeaveOperations/accrual/run";
        var admin = TestUsers.Admin;
        var body = await ExpectStatusAsync(admin, HttpMethod.Post, path, expected, new RunLeaveAccrualRequestModel
        {
            OrganizationId = organization.Id,
            AsOfUtc = AsOf,
        });
        return ParseJson(body, admin, HttpMethod.Post, path);
    }

    private async Task<System.Text.Json.JsonElement> RunResetAsync(HttpStatusCode expected)
    {
        const string path = "/api/LeaveOperations/year-reset/run";
        var admin = TestUsers.Admin;
        var body = await ExpectStatusAsync(admin, HttpMethod.Post, path, expected, new RunLeaveYearResetRequestModel
        {
            OrganizationId = _resetClashOrg.Id,
            LeaveYearStartDateUtc = LeaveYearStart,
        });
        return ParseJson(body, admin, HttpMethod.Post, path);
    }

    private Task<LeaveBalance> BalanceAsync(int balanceId)
        => Factory.QueryDatabaseAsync(db => db.LeaveBalances.AsNoTracking().SingleAsync(b => b.Id == balanceId));

    private Task<LeaveRequest> RequestAsync(int requestId)
        => Factory.QueryDatabaseAsync(db => db.LeaveRequests.AsNoTracking().SingleAsync(r => r.Id == requestId));

    private Task<int> RunCountAsync(int organizationId, LeaveAccrualRunKind kind, DateTime periodStart)
        => Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .CountAsync(r => r.OrganizationId == organizationId && r.RunKind == kind && r.PeriodStartDate == periodStart));

    private static LeaveAccrualRun AccrualRun(int organizationId, int leaveTypeId, DateTime start, DateTime end) => new()
    {
        OrganizationId = organizationId,
        LeaveTypeId = leaveTypeId,
        RunKind = LeaveAccrualRunKind.Accrual,
        AccrualFrequency = AccrualFrequency.Monthly,
        PeriodStartDate = start,
        PeriodEndDate = end,
        AsOfDate = start,
        CompletedAtUtc = DateTime.UtcNow,
    };

    private static LeaveAccrualRun YearResetRun(int organizationId, DateTime start) => new()
    {
        OrganizationId = organizationId,
        LeaveTypeId = null,
        RunKind = LeaveAccrualRunKind.YearReset,
        PeriodStartDate = start,
        PeriodEndDate = start.AddYears(1).AddDays(-1),
        AsOfDate = start,
        CompletedAtUtc = DateTime.UtcNow,
    };
}
