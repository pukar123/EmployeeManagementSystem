using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using MockQueryable;
using Moq;

namespace EMS.Application.UnitTests.Leave;

/// <summary>B18 U31 (AC-17): balance items carry the leave type's name and unit word; existing fields are unchanged.</summary>
public class LeaveBalanceServiceTests
{
    private const int EmployeeId = 102;

    [Test]
    public async Task U31_Balances_IncludeLeaveTypeNameAndUnit()
    {
        var annual = new LeaveType { Id = 3, OrganizationId = 1, Name = "Annual leave", Unit = LeaveUnit.Hours };
        var personal = new LeaveType { Id = 4, OrganizationId = 1, Name = "Personal leave", Unit = LeaveUnit.Days };
        var balances = new List<LeaveBalance>
        {
            new() { Id = 20, OrganizationId = 1, EmployeeId = EmployeeId, LeaveTypeId = 4, LeaveType = personal, OpeningBalance = 1m },
            new() { Id = 10, OrganizationId = 1, EmployeeId = EmployeeId, LeaveTypeId = 3, LeaveType = annual, OpeningBalance = 40m, AccruedAmount = 2.92m, UsedAmount = 8m },
        };
        var repository = new Mock<ILeaveBalanceRepository>();
        repository.Setup(x => x.GetQueryable()).Returns(() => balances.BuildMock());
        var access = new Mock<ILeaveEmployeeAccessService>();
        var sut = new LeaveBalanceService(repository.Object, access.Object);

        var list = await sut.GetByEmployeeAsync(EmployeeId);
        var one = await sut.GetByEmployeeAndTypeAsync(EmployeeId, 4);

        Assert.Multiple(() =>
        {
            Assert.That(list.Select(x => x.LeaveTypeName), Is.EqualTo(new[] { "Annual leave", "Personal leave" }));
            Assert.That(list.Select(x => x.UnitLabel), Is.EqualTo(new[] { "hours", "days" }));
            Assert.That(list[0].LeaveTypeId, Is.EqualTo(3), "existing fields stay");
            Assert.That(list[0].AvailableAmount, Is.EqualTo(34.92m));
            Assert.That(one.LeaveTypeName, Is.EqualTo("Personal leave"));
            Assert.That(one.UnitLabel, Is.EqualTo("days"));
            Assert.That(one.AvailableAmount, Is.EqualTo(1m));
        });
        access.Verify(x => x.EnsureCanViewEmployeeLeaveAsync(EmployeeId, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }
}
