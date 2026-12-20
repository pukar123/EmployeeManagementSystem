using System.Net;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Leave;
using EMS.Domain.Database;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// B27-02 to B27-04: <c>LeaveRequest.RowVersion</c> clash protection on a real SQL Server, which InMemory never checks.
/// Seeds its own organisation: manager M (role key MANAGER has <c>manager.team</c>), reports C (clash case) and
/// K (control case) with 10 days each, and S (stale-save case). Each case has its own request.
/// </summary>
public sealed class LeaveConcurrencyTests : SqlServerTestFixture
{
    private const decimal OpeningDays = 10m;

    private OneShotClashInterceptor? _clash;
    private SeededEmployee _manager = null!;
    private int _staleRequestId;
    private int _clashRequestId;
    private int _clashBalanceId;
    private int _controlRequestId;
    private int _controlBalanceId;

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
        var organization = await Seed.AddOrganizationAsync("B27 Leave Org");
        await Seed.GrantMenuAsync(TestSeed.ManagerRoleKey, TestSeed.ManagerTeamMenuKey);

        _manager = await Seed.AddEmployeeAsync(organization, "M");
        var clashEmployee = await Seed.AddEmployeeAsync(organization, "C", _manager);
        var controlEmployee = await Seed.AddEmployeeAsync(organization, "K", _manager);
        var staleEmployee = await Seed.AddEmployeeAsync(organization, "S", _manager);

        var leaveType = await Seed.AddLeaveTypeAsync(organization, "B27 Annual Leave");
        _clashBalanceId = await Seed.AddLeaveBalanceAsync(clashEmployee, organization, leaveType, OpeningDays);
        _controlBalanceId = await Seed.AddLeaveBalanceAsync(controlEmployee, organization, leaveType, OpeningDays);

        var day = new DateTime(2027, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        _staleRequestId = await Seed.AddPendingLeaveRequestAsync(staleEmployee, organization, leaveType, day);
        _clashRequestId = await Seed.AddPendingLeaveRequestAsync(clashEmployee, organization, leaveType, day);
        _controlRequestId = await Seed.AddPendingLeaveRequestAsync(controlEmployee, organization, leaveType, day);
    }

    [Test]
    public async Task B27_02_StaleSecondSave_IsRejected_AndFirstChangeIsKept()
    {
        using var firstScope = Factory.Services.CreateScope();
        using var secondScope = Factory.Services.CreateScope();
        var firstDb = firstScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var secondDb = secondScope.ServiceProvider.GetRequiredService<AppDbContext>();

        var first = await firstDb.LeaveRequests.SingleAsync(r => r.Id == _staleRequestId);
        var second = await secondDb.LeaveRequests.SingleAsync(r => r.Id == _staleRequestId);
        var versionBefore = first.RowVersion.ToArray();

        first.Status = LeaveRequestStatus.Approved;
        first.DecisionComment = "B27-02 first save";
        first.UpdatedAtUtc = DateTime.UtcNow;
        await firstDb.SaveChangesAsync();

        second.Status = LeaveRequestStatus.Rejected;
        second.DecisionComment = "B27-02 stale save";
        second.UpdatedAtUtc = DateTime.UtcNow;
        Assert.ThrowsAsync<DbUpdateConcurrencyException>(
            () => secondDb.SaveChangesAsync(),
            "Saving a stale copy must fail the RowVersion check.");

        var stored = await Factory.QueryDatabaseAsync(db => db.LeaveRequests.AsNoTracking()
            .SingleAsync(r => r.Id == _staleRequestId));

        Assert.Multiple(() =>
        {
            Assert.That(versionBefore, Is.Not.Empty, "SQL Server must generate a RowVersion on insert.");
            Assert.That(stored.RowVersion, Is.Not.Empty, "Stored RowVersion");
            Assert.That(stored.RowVersion, Is.Not.EqualTo(versionBefore), "The first save must change the RowVersion.");
            Assert.That(stored.Status, Is.EqualTo(LeaveRequestStatus.Approved), "The first change must be kept.");
            Assert.That(stored.DecisionComment, Is.EqualTo("B27-02 first save"), "The first change must be kept.");
        });
    }

    [Test]
    public async Task B27_03_ApproveAfterAClash_Returns409_AndSavesNothing()
    {
        var usedBefore = await UsedAmountAsync(_clashBalanceId);
        Clash.Arm<LeaveRequest>(_clashRequestId);

        var path = Approve(_clashRequestId);
        var manager = TestUsers.Manager(_manager);
        var body = await ExpectStatusAsync(manager, HttpMethod.Post, path, HttpStatusCode.Conflict, new ApproveLeaveRequestRequestModel());
        var json = ParseJson(body, manager, HttpMethod.Post, path);

        var stored = await Factory.QueryDatabaseAsync(db => db.LeaveRequests.AsNoTracking()
            .SingleAsync(r => r.Id == _clashRequestId));
        var usedAfter = await UsedAmountAsync(_clashBalanceId);
        var ledgerEntries = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(e => e.LeaveRequestId == _clashRequestId));

        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.Target<LeaveRequest>(_clashRequestId)), "The test clash must have run before the save.");
            Assert.That(ledgerEntries, Is.EqualTo(0), "B17 AC 6: a request clash saves no Taken ledger entry either.");
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo(LeaveApprovalMessages.ConcurrencyConflict),
                BodyMessage(manager, HttpMethod.Post, path, "message", "the concurrency conflict message", body));
            Assert.That(stored.Status, Is.EqualTo(LeaveRequestStatus.Pending), "The request must still be pending.");
            Assert.That(stored.ReviewedByEmployeeId, Is.Null, "No reviewer may be stored.");
            Assert.That(usedAfter, Is.EqualTo(usedBefore), "The balance deduction must be rolled back with the status change.");
        });
    }

    [Test]
    public async Task B27_04_ApproveWithoutAClash_Returns200_AndDeductsTheBalance()
    {
        var usedBefore = await UsedAmountAsync(_controlBalanceId);

        var path = Approve(_controlRequestId);
        await ExpectStatusAsync(TestUsers.Manager(_manager), HttpMethod.Post, path, HttpStatusCode.OK, new ApproveLeaveRequestRequestModel());

        var stored = await Factory.QueryDatabaseAsync(db => db.LeaveRequests.AsNoTracking()
            .SingleAsync(r => r.Id == _controlRequestId));
        var usedAfter = await UsedAmountAsync(_controlBalanceId);

        Assert.Multiple(() =>
        {
            Assert.That(stored.Status, Is.EqualTo(LeaveRequestStatus.Approved), "Status");
            Assert.That(stored.ReviewedByEmployeeId, Is.EqualTo(_manager.EmployeeId), "Reviewer");
            Assert.That(usedAfter, Is.EqualTo(usedBefore + stored.RequestedAmount), "UsedAmount must grow by the requested amount.");
        });
    }

    private Task<decimal> UsedAmountAsync(int balanceId)
        => Factory.QueryDatabaseAsync(db => db.LeaveBalances.AsNoTracking()
            .Where(b => b.Id == balanceId)
            .Select(b => b.UsedAmount)
            .SingleAsync());

    private static string Approve(int requestId) => $"/api/LeaveRequests/{requestId}/approve";
}
