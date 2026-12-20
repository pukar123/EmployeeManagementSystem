using System.Text.Json;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Authorization;
using EMS.Application.Services.Leave;
using EMS.Application.Services.Manager;
using EMS.Application.Services.Notifications;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Moq;

namespace EMS.Application.UnitTests.Leave;

/// <summary>
/// B17 L-U1 and L-U2: approval writes one Taken entry and cancelling approved leave writes one Refund entry, each added
/// before the single save that also changes the balance (AC 5, 7, 8, 9). Rejection and pending cancellations write none.
/// </summary>
public class LeaveLedgerApprovalAndCancelTests
{
    private const int OrganizationId = 1;
    private const int EmployeeId = 20;
    private const int LeaveTypeId = 3;
    private const int RequestId = 500;
    private const int BalanceId = 70;
    private const int ReviewerEmployeeId = 10;
    private const int CurrentUserId = 42;

    private LeaveRequest _request = null!;
    private LeaveBalance _balance = null!;
    private FakeLeaveLedgerRepository _ledger = null!;
    private Mock<ILeaveRequestRepository> _requests = null!;
    private Mock<ILeaveBalanceRepository> _balances = null!;
    private Mock<IIdentityContext> _identity = null!;

    [SetUp]
    public void SetUp()
    {
        _request = new LeaveRequest
        {
            Id = RequestId,
            OrganizationId = OrganizationId,
            EmployeeId = EmployeeId,
            LeaveTypeId = LeaveTypeId,
            StartDateUtc = new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc),
            EndDateUtc = new DateTime(2027, 2, 3, 0, 0, 0, DateTimeKind.Utc),
            Unit = LeaveUnit.Days,
            RequestedAmount = 3m,
            Status = LeaveRequestStatus.Pending,
        };
        _balance = new LeaveBalance
        {
            Id = BalanceId,
            OrganizationId = OrganizationId,
            EmployeeId = EmployeeId,
            LeaveTypeId = LeaveTypeId,
            OpeningBalance = 0m,
            AccruedAmount = 12m,
            UsedAmount = 0m,
        };
        _ledger = new FakeLeaveLedgerRepository();

        _requests = new Mock<ILeaveRequestRepository>();
        _requests.Setup(x => x.GetByIdAsync(RequestId, It.IsAny<CancellationToken>())).ReturnsAsync(() => _request);
        _requests.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        _balances = new Mock<ILeaveBalanceRepository>();
        _balances.Setup(x => x.GetByEmployeeAndTypeAsync(EmployeeId, LeaveTypeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _balance);

        _identity = new Mock<IIdentityContext>();
        _identity.Setup(x => x.GetCurrent()).Returns(new UserIdentitySnapshot { UserId = CurrentUserId });
    }

    // ---------- L-U1: approval ----------

    [Test]
    public async Task L_U1_Approve_WritesOneTakenEntry_WithTheDeduction()
    {
        var before = DateTime.UtcNow;

        await CreateApprovalService().ApproveAsync(RequestId, new ApproveLeaveRequestRequestModel(), CancellationToken.None);

        var entry = _ledger.Entries.Single();
        var inputs = Inputs(entry);
        Assert.Multiple(() =>
        {
            Assert.That(_balance.UsedAmount, Is.EqualTo(3m), "deduction");
            Assert.That(entry.EntryType, Is.EqualTo(LeaveLedgerEntryType.Taken));
            Assert.That(entry.Amount, Is.EqualTo(-3m), "negative");
            Assert.That(entry.Source, Is.EqualTo(LeaveLedgerSource.Approval));
            Assert.That(entry.LeaveRequestId, Is.EqualTo(RequestId));
            Assert.That(entry.LeaveAccrualRunId, Is.Null);
            Assert.That(entry.LeaveBalance, Is.SameAs(_balance));
            Assert.That(entry.LeaveBalanceId, Is.EqualTo(BalanceId));
            Assert.That(entry.OrganizationId, Is.EqualTo(OrganizationId));
            Assert.That(entry.EmployeeId, Is.EqualTo(EmployeeId));
            Assert.That(entry.LeaveTypeId, Is.EqualTo(LeaveTypeId));
            Assert.That(entry.RecordedByUserId, Is.EqualTo(CurrentUserId));
            Assert.That(entry.RecordedAtUtc, Is.GreaterThanOrEqualTo(before));
            Assert.That(entry.EffectiveDate, Is.EqualTo(entry.RecordedAtUtc.Date), "dated the approval date");
            Assert.That(entry.EffectiveDate, Is.EqualTo(_request.ReviewedAtUtc!.Value.Date));

            Assert.That(inputs.GetProperty("v").GetInt32(), Is.EqualTo(1));
            Assert.That(inputs.GetProperty("requestedAmount").GetDecimal(), Is.EqualTo(3m));
            Assert.That(inputs.GetProperty("unit").GetString(), Is.EqualTo("Days"));
            Assert.That(inputs.GetProperty("startDate").GetString(), Is.EqualTo("2027-02-01"));
            Assert.That(inputs.GetProperty("endDate").GetString(), Is.EqualTo("2027-02-03"));
            Assert.That(inputs.GetProperty("reviewerEmployeeId").GetInt32(), Is.EqualTo(ReviewerEmployeeId));
            Assert.That(inputs.GetProperty("availableBefore").GetDecimal(), Is.EqualTo(12m));
        });
        _balances.Verify(x => x.Update(_balance), Times.Once);
        _requests.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task L_U1_Reject_WritesNoEntry()
    {
        await CreateApprovalService().RejectAsync(
            RequestId,
            new RejectLeaveRequestRequestModel { Reason = "Short-staffed" },
            CancellationToken.None);

        Assert.That(_ledger.Entries, Is.Empty);
        Assert.That(_balance.UsedAmount, Is.EqualTo(0m));
    }

    // ---------- L-U2: cancellation ----------

    [Test]
    public async Task L_U2_CancelApproved_WritesOneRefund_ForTheFullAmount()
    {
        _request.Status = LeaveRequestStatus.Approved;
        _balance.UsedAmount = 3m;

        await CreateRequestService().CancelAsync(RequestId, CancellationToken.None);

        var entry = _ledger.Entries.Single();
        var inputs = Inputs(entry);
        Assert.Multiple(() =>
        {
            Assert.That(_balance.UsedAmount, Is.EqualTo(0m));
            Assert.That(entry.EntryType, Is.EqualTo(LeaveLedgerEntryType.Refund));
            Assert.That(entry.Amount, Is.EqualTo(3m), "positive");
            Assert.That(entry.Source, Is.EqualTo(LeaveLedgerSource.Cancellation));
            Assert.That(entry.LeaveRequestId, Is.EqualTo(RequestId));
            Assert.That(entry.LeaveBalance, Is.SameAs(_balance));
            Assert.That(entry.RecordedByUserId, Is.EqualTo(CurrentUserId));
            Assert.That(entry.EffectiveDate, Is.EqualTo(entry.RecordedAtUtc.Date), "dated the cancellation date");
            Assert.That(entry.Note, Is.Null, "nothing clamped");
            Assert.That(inputs.GetProperty("usedBefore").GetDecimal(), Is.EqualTo(3m));
            Assert.That(inputs.GetProperty("usedAfter").GetDecimal(), Is.EqualTo(0m));
            Assert.That(inputs.GetProperty("clampedAmount").GetDecimal(), Is.EqualTo(0m));
        });
        _requests.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task L_U2_CancelApproved_AfterAReset_RefundsOnlyWhatWasRestored_WithANote()
    {
        // E10: approved last year (3.00), the reset zeroed UsedAmount and 1.00 has been used since.
        _request.Status = LeaveRequestStatus.Approved;
        _balance.UsedAmount = 1m;

        await CreateRequestService().CancelAsync(RequestId, CancellationToken.None);

        var entry = _ledger.Entries.Single();
        Assert.Multiple(() =>
        {
            Assert.That(_balance.UsedAmount, Is.EqualTo(0m));
            Assert.That(entry.Amount, Is.EqualTo(1m));
            Assert.That(entry.Note, Is.EqualTo(
                "Only 1.00 of 3.00 could be restored because the balance's used amount was lower (for example after a year reset)."));
            Assert.That(Inputs(entry).GetProperty("clampedAmount").GetDecimal(), Is.EqualTo(2m));
        });
    }

    [Test]
    public async Task L_U2_CancelApproved_WhenNothingCanBeRestored_WritesNoEntry()
    {
        _request.Status = LeaveRequestStatus.Approved;
        _balance.UsedAmount = 0m;

        await CreateRequestService().CancelAsync(RequestId, CancellationToken.None);

        Assert.That(_ledger.Entries, Is.Empty);
    }

    [TestCase(LeaveRequestStatus.Pending)]
    [TestCase(LeaveRequestStatus.ModifiedPending)]
    public async Task L_U2_CancelPending_WritesNoEntry(LeaveRequestStatus status)
    {
        _request.Status = status;
        _balance.UsedAmount = 5m;

        await CreateRequestService().CancelAsync(RequestId, CancellationToken.None);

        Assert.That(_ledger.Entries, Is.Empty);
        Assert.That(_balance.UsedAmount, Is.EqualTo(5m));
    }

    private LeaveApprovalService CreateApprovalService()
    {
        var access = new Mock<ILeaveApprovalAccessService>();
        access.Setup(x => x.EnsureCanDecideAsync(It.IsAny<LeaveRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ReviewerEmployeeId);

        return new LeaveApprovalService(
            _requests.Object,
            _balances.Object,
            new Mock<ILeaveTypeRepository>().Object,
            new Mock<IBaseRepository<Employee>>().Object,
            access.Object,
            new Mock<IManagerTeamAccessService>().Object,
            new Mock<IEmsNotificationProducer>().Object,
            _ledger,
            _identity.Object);
    }

    private LeaveRequestService CreateRequestService()
    {
        var access = new Mock<ILeaveEmployeeAccessService>();
        access.Setup(x => x.EnsureCanManageEmployeeLeaveAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        return new LeaveRequestService(
            _requests.Object,
            _balances.Object,
            new Mock<ILeaveTypeRepository>().Object,
            new Mock<IBaseRepository<Employee>>().Object,
            access.Object,
            new Mock<IEmsNotificationProducer>().Object,
            _ledger,
            _identity.Object);
    }

    private static JsonElement Inputs(LeaveLedgerEntry entry)
    {
        using var document = JsonDocument.Parse(entry.InputsJson!);
        return document.RootElement.Clone();
    }
}
