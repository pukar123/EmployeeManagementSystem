using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Leave;
using EMS.Application.Services.Notifications;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using MockQueryable;
using Moq;
using Pukar.Shared;

namespace EMS.Application.UnitTests;

public class LeaveRequestServiceTests
{
    private static IEmsNotificationProducer CreateNotificationProducer()
    {
        var mock = new Mock<IEmsNotificationProducer>();
        mock.Setup(x => x.NotifyLeaveSubmittedAsync(It.IsAny<LeaveRequest>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return mock.Object;
    }

    [Test]
    public void CreateAsync_Throws_WhenDateRangeOverlaps()
    {
        var requestRepo = new Mock<ILeaveRequestRepository>();
        var balanceRepo = new Mock<ILeaveBalanceRepository>();
        var leaveTypeRepo = new Mock<ILeaveTypeRepository>();
        var employeeRepo = new Mock<IBaseRepository<Employee>>();
        var leaveEmployeeAccess = new Mock<ILeaveEmployeeAccessService>();
        leaveEmployeeAccess
            .Setup(x => x.EnsureCanManageEmployeeLeaveAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var existing = new List<LeaveRequest>
        {
            new()
            {
                Id = 5,
                EmployeeId = 10,
                LeaveTypeId = 3,
                StartDateUtc = new DateTime(2026, 5, 10),
                EndDateUtc = new DateTime(2026, 5, 12),
                Status = LeaveRequestStatus.Pending,
            },
        };

        requestRepo.Setup(x => x.GetQueryable()).Returns(existing.BuildMock());
        leaveTypeRepo.Setup(x => x.GetByIdAsync(3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LeaveType { Id = 3, OrganizationId = 1, IsActive = true });
        employeeRepo.Setup(x => x.GetByIdAsync(10, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Employee { Id = 10, OrganizationId = 1 });
        balanceRepo.Setup(x => x.GetByEmployeeAndTypeAsync(10, 3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LeaveBalance { EmployeeId = 10, LeaveTypeId = 3, OpeningBalance = 10 });

        var sut = new LeaveRequestService(
            requestRepo.Object,
            balanceRepo.Object,
            leaveTypeRepo.Object,
            employeeRepo.Object,
            leaveEmployeeAccess.Object,
            CreateNotificationProducer(),
            new EMS.Application.UnitTests.Leave.FakeLeaveLedgerRepository(),
            new Mock<EMS.Application.Services.Authorization.IIdentityContext>().Object);

        var request = new CreateLeaveRequestRequestModel
        {
            EmployeeId = 10,
            LeaveTypeId = 3,
            StartDateUtc = new DateTime(2026, 5, 11),
            EndDateUtc = new DateTime(2026, 5, 15),
            RequestedAmount = 2,
        };

        var ex = Assert.ThrowsAsync<BusinessRuleException>(async () => await sut.CreateAsync(request, CancellationToken.None));
        Assert.That(ex!.Message, Is.EqualTo("Requested date range overlaps an existing leave request."));
    }

    [Test]
    public void CreateAsync_Throws_WhenInsufficientBalance()
    {
        var requestRepo = new Mock<ILeaveRequestRepository>();
        var balanceRepo = new Mock<ILeaveBalanceRepository>();
        var leaveTypeRepo = new Mock<ILeaveTypeRepository>();
        var employeeRepo = new Mock<IBaseRepository<Employee>>();
        var leaveEmployeeAccess = new Mock<ILeaveEmployeeAccessService>();
        leaveEmployeeAccess
            .Setup(x => x.EnsureCanManageEmployeeLeaveAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        requestRepo.Setup(x => x.GetQueryable()).Returns(new List<LeaveRequest>().BuildMock());
        leaveTypeRepo.Setup(x => x.GetByIdAsync(3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LeaveType { Id = 3, OrganizationId = 1, IsActive = true });
        employeeRepo.Setup(x => x.GetByIdAsync(10, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Employee { Id = 10, OrganizationId = 1 });
        balanceRepo.Setup(x => x.GetByEmployeeAndTypeAsync(10, 3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LeaveBalance
            {
                EmployeeId = 10,
                LeaveTypeId = 3,
                OpeningBalance = 1,
                AccruedAmount = 0,
                AdjustedAmount = 0,
                CarryForwardAmount = 0,
                UsedAmount = 0,
            });

        var sut = new LeaveRequestService(
            requestRepo.Object,
            balanceRepo.Object,
            leaveTypeRepo.Object,
            employeeRepo.Object,
            leaveEmployeeAccess.Object,
            CreateNotificationProducer(),
            new EMS.Application.UnitTests.Leave.FakeLeaveLedgerRepository(),
            new Mock<EMS.Application.Services.Authorization.IIdentityContext>().Object);

        var request = new CreateLeaveRequestRequestModel
        {
            EmployeeId = 10,
            LeaveTypeId = 3,
            StartDateUtc = new DateTime(2026, 5, 20),
            EndDateUtc = new DateTime(2026, 5, 21),
            RequestedAmount = 2,
        };

        var ex = Assert.ThrowsAsync<BusinessRuleException>(async () => await sut.CreateAsync(request, CancellationToken.None));
        Assert.That(ex!.Message, Is.EqualTo("Insufficient leave balance for this request."));
    }

    [Test]
    public async Task GetAdminSummaryAsync_ReturnsExpectedCounts()
    {
        var requestRepo = new Mock<ILeaveRequestRepository>();
        var balanceRepo = new Mock<ILeaveBalanceRepository>();
        var leaveTypeRepo = new Mock<ILeaveTypeRepository>();
        var employeeRepo = new Mock<IBaseRepository<Employee>>();
        var leaveEmployeeAccess = new Mock<ILeaveEmployeeAccessService>();

        var rows = new List<LeaveRequest>
        {
            new() { Id = 1, OrganizationId = 9, EmployeeId = 11, LeaveTypeId = 1, StartDateUtc = new DateTime(2026, 5, 1), EndDateUtc = new DateTime(2026, 5, 4), Status = LeaveRequestStatus.Pending },
            new() { Id = 2, OrganizationId = 9, EmployeeId = 12, LeaveTypeId = 1, StartDateUtc = new DateTime(2026, 4, 29), EndDateUtc = new DateTime(2026, 5, 2), Status = LeaveRequestStatus.ModifiedPending },
            new() { Id = 3, OrganizationId = 9, EmployeeId = 13, LeaveTypeId = 1, StartDateUtc = new DateTime(2026, 5, 2), EndDateUtc = new DateTime(2026, 5, 6), Status = LeaveRequestStatus.Approved },
            new() { Id = 4, OrganizationId = 9, EmployeeId = 14, LeaveTypeId = 1, StartDateUtc = new DateTime(2026, 5, 1), EndDateUtc = new DateTime(2026, 5, 1), Status = LeaveRequestStatus.Cancelled },
            new() { Id = 5, OrganizationId = 9, EmployeeId = 15, LeaveTypeId = 1, StartDateUtc = new DateTime(2026, 4, 1), EndDateUtc = new DateTime(2026, 4, 2), Status = LeaveRequestStatus.Rejected },
            new() { Id = 6, OrganizationId = 77, EmployeeId = 16, LeaveTypeId = 1, StartDateUtc = new DateTime(2026, 5, 1), EndDateUtc = new DateTime(2026, 5, 2), Status = LeaveRequestStatus.Pending },
        };
        requestRepo.Setup(x => x.GetQueryable()).Returns(rows.BuildMock());

        var sut = new LeaveRequestService(
            requestRepo.Object,
            balanceRepo.Object,
            leaveTypeRepo.Object,
            employeeRepo.Object,
            leaveEmployeeAccess.Object,
            CreateNotificationProducer(),
            new EMS.Application.UnitTests.Leave.FakeLeaveLedgerRepository(),
            new Mock<EMS.Application.Services.Authorization.IIdentityContext>().Object);

        var result = await sut.GetAdminSummaryAsync(9, new DateTime(2026, 5, 2), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.OrganizationId, Is.EqualTo(9));
            Assert.That(result.AppliedCount, Is.EqualTo(2));
            Assert.That(result.ApprovedCount, Is.EqualTo(1));
            Assert.That(result.RejectedCount, Is.EqualTo(1));
            Assert.That(result.CancelledCount, Is.EqualTo(1));
            Assert.That(result.CurrentlyOnLeaveCount, Is.EqualTo(3));
        });
    }

    [Test]
    public void GetAdminSummaryAsync_Throws_WhenOrganizationIdIsInvalid()
    {
        var requestRepo = new Mock<ILeaveRequestRepository>();
        var balanceRepo = new Mock<ILeaveBalanceRepository>();
        var leaveTypeRepo = new Mock<ILeaveTypeRepository>();
        var employeeRepo = new Mock<IBaseRepository<Employee>>();
        var leaveEmployeeAccess = new Mock<ILeaveEmployeeAccessService>();

        requestRepo.Setup(x => x.GetQueryable()).Returns(new List<LeaveRequest>().BuildMock());
        var sut = new LeaveRequestService(
            requestRepo.Object,
            balanceRepo.Object,
            leaveTypeRepo.Object,
            employeeRepo.Object,
            leaveEmployeeAccess.Object,
            CreateNotificationProducer(),
            new EMS.Application.UnitTests.Leave.FakeLeaveLedgerRepository(),
            new Mock<EMS.Application.Services.Authorization.IIdentityContext>().Object);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(async () =>
            await sut.GetAdminSummaryAsync(0, DateTime.UtcNow, CancellationToken.None));
        Assert.That(ex!.Message, Is.EqualTo("Organization id must be greater than zero."));
    }

    [TestCase(2, 5, 3)]
    [TestCase(4, 1, 0)] // clamped at zero (e.g. after a leave-year reset)
    public async Task CancelAsync_RestoresUsedBalance_WhenRequestWasApproved(
        decimal requestedAmount,
        decimal usedBefore,
        decimal expectedUsed)
    {
        var (sut, requestRepo, balanceRepo, request, balance) = CreateCancelSut(LeaveRequestStatus.Approved);
        request.RequestedAmount = requestedAmount;
        balance.UsedAmount = usedBefore;

        var result = await sut.CancelAsync(request.Id, CancellationToken.None);

        Assert.That(result.Status, Is.EqualTo(LeaveRequestStatus.Cancelled));
        Assert.That(balance.UsedAmount, Is.EqualTo(expectedUsed));
        balanceRepo.Verify(x => x.Update(balance), Times.Once);
        requestRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(LeaveRequestStatus.Pending)]
    [TestCase(LeaveRequestStatus.ModifiedPending)]
    public async Task CancelAsync_LeavesBalanceUnchanged_WhenRequestWasPending(LeaveRequestStatus status)
    {
        var (sut, _, balanceRepo, request, balance) = CreateCancelSut(status);
        balance.UsedAmount = 5;

        var result = await sut.CancelAsync(request.Id, CancellationToken.None);

        Assert.That(result.Status, Is.EqualTo(LeaveRequestStatus.Cancelled));
        Assert.That(balance.UsedAmount, Is.EqualTo(5m));
        balanceRepo.Verify(
            x => x.GetByEmployeeAndTypeAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public void CancelAsync_MapsConcurrencyConflict()
    {
        var (sut, requestRepo, _, request, _) = CreateCancelSut(LeaveRequestStatus.Approved);
        requestRepo.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Row version mismatch."));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(async () =>
            await sut.CancelAsync(request.Id, CancellationToken.None));

        Assert.That(ex!.Message, Is.EqualTo(LeaveApprovalMessages.ConcurrencyConflict));
    }

    [Test]
    public void CancelAsync_BalanceClash_UsesTheBalanceMessage()
    {
        // B12 U17: cancelling approved leave saves the request and its balance together; when the balance is the row
        // that clashed (DbUpdateConcurrencyException.Entries), the 409 names the balance. S8 proves it on SQL Server.
        var (_, _, _, request, balance) = CreateCancelSut(LeaveRequestStatus.Approved);

        Assert.Multiple(() =>
        {
            Assert.That(
                LeaveApprovalMessages.ForConcurrencyConflict(new object?[] { request, balance }),
                Is.EqualTo(LeaveApprovalMessages.BalanceConcurrencyConflict));
            Assert.That(
                LeaveApprovalMessages.ForConcurrencyConflict(new object?[] { request }),
                Is.EqualTo(LeaveApprovalMessages.ConcurrencyConflict));
        });
    }

    private static (
        LeaveRequestService Sut,
        Mock<ILeaveRequestRepository> RequestRepo,
        Mock<ILeaveBalanceRepository> BalanceRepo,
        LeaveRequest Request,
        LeaveBalance Balance) CreateCancelSut(LeaveRequestStatus status)
    {
        var request = new LeaveRequest
        {
            Id = 77,
            OrganizationId = 1,
            EmployeeId = 10,
            LeaveTypeId = 3,
            RequestedAmount = 2,
            Status = status,
        };
        var balance = new LeaveBalance { EmployeeId = 10, LeaveTypeId = 3, OpeningBalance = 10 };

        var requestRepo = new Mock<ILeaveRequestRepository>();
        requestRepo.Setup(x => x.GetByIdAsync(77, It.IsAny<CancellationToken>())).ReturnsAsync(request);
        requestRepo.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var balanceRepo = new Mock<ILeaveBalanceRepository>();
        balanceRepo.Setup(x => x.GetByEmployeeAndTypeAsync(10, 3, It.IsAny<CancellationToken>())).ReturnsAsync(balance);

        var leaveEmployeeAccess = new Mock<ILeaveEmployeeAccessService>();
        leaveEmployeeAccess
            .Setup(x => x.EnsureCanManageEmployeeLeaveAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var sut = new LeaveRequestService(
            requestRepo.Object,
            balanceRepo.Object,
            new Mock<ILeaveTypeRepository>().Object,
            new Mock<IBaseRepository<Employee>>().Object,
            leaveEmployeeAccess.Object,
            CreateNotificationProducer(),
            new EMS.Application.UnitTests.Leave.FakeLeaveLedgerRepository(),
            new Mock<EMS.Application.Services.Authorization.IIdentityContext>().Object);

        return (sut, requestRepo, balanceRepo, request, balance);
    }
}
