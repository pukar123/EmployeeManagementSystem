using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using Moq;
using Pukar.Shared;

namespace EMS.Application.UnitTests;

public class LeavePolicyRuleServiceTests
{
    [Test]
    public async Task DeleteAsync_RemovesPolicyRule_WhenItExists()
    {
        var policyRuleRepo = new Mock<ILeavePolicyRuleRepository>();
        var leaveTypeRepo = new Mock<ILeaveTypeRepository>();
        var entity = new LeavePolicyRule { Id = 5, LeaveTypeId = 3, OrganizationId = 1 };

        policyRuleRepo.Setup(x => x.GetByIdAsync(5, It.IsAny<CancellationToken>())).ReturnsAsync(entity);
        policyRuleRepo.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var sut = new LeavePolicyRuleService(policyRuleRepo.Object, leaveTypeRepo.Object);

        var deleted = await sut.DeleteAsync(5, CancellationToken.None);

        Assert.That(deleted, Is.True);
        policyRuleRepo.Verify(x => x.Remove(entity), Times.Once);
        policyRuleRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public void DeleteAsync_Throws_WhenPolicyRuleMissing()
    {
        var policyRuleRepo = new Mock<ILeavePolicyRuleRepository>();
        var leaveTypeRepo = new Mock<ILeaveTypeRepository>();
        policyRuleRepo.Setup(x => x.GetByIdAsync(5, It.IsAny<CancellationToken>())).ReturnsAsync((LeavePolicyRule?)null);

        var sut = new LeavePolicyRuleService(policyRuleRepo.Object, leaveTypeRepo.Object);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(async () => await sut.DeleteAsync(5, CancellationToken.None));
        Assert.That(ex!.Message, Is.EqualTo("Leave policy rule was not found."));
    }

    // B17 review C1: negative rates and caps would change balances in ways the leave ledger does not record.

    [TestCase(-0.5, null, LeavePolicyRuleMessages.NegativeAccrualRate, TestName = "C1 create refuses a negative accrual rate")]
    [TestCase(1.0, -1.0, LeavePolicyRuleMessages.NegativeCarryForwardCap, TestName = "C1 create refuses a negative carry-forward cap")]
    public void CreateAsync_RefusesNegativeAmounts(double rate, double? cap, string expected)
    {
        var policyRuleRepo = new Mock<ILeavePolicyRuleRepository>();
        var leaveTypeRepo = new Mock<ILeaveTypeRepository>();
        leaveTypeRepo.Setup(x => x.GetByIdAsync(3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LeaveType { Id = 3, OrganizationId = 1 });
        var sut = new LeavePolicyRuleService(policyRuleRepo.Object, leaveTypeRepo.Object);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => sut.CreateAsync(new CreateLeavePolicyRuleRequestModel
        {
            OrganizationId = 1,
            LeaveTypeId = 3,
            AccrualRatePerPeriod = (decimal)rate,
            MaximumCarryForward = cap.HasValue ? (decimal)cap.Value : null,
            EffectiveFromDateUtc = new DateTime(2026, 1, 1),
        }));

        Assert.That(ex!.Message, Is.EqualTo(expected));
        policyRuleRepo.Verify(x => x.AddAsync(It.IsAny<LeavePolicyRule>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(-1.67, null, LeavePolicyRuleMessages.NegativeAccrualRate, TestName = "C1 update refuses a negative accrual rate")]
    [TestCase(1.67, -0.01, LeavePolicyRuleMessages.NegativeCarryForwardCap, TestName = "C1 update refuses a negative carry-forward cap")]
    public void UpdateAsync_RefusesNegativeAmounts(double rate, double? cap, string expected)
    {
        var policyRuleRepo = new Mock<ILeavePolicyRuleRepository>();
        var entity = new LeavePolicyRule { Id = 5, LeaveTypeId = 3, OrganizationId = 1, AccrualRatePerPeriod = 1m };
        policyRuleRepo.Setup(x => x.GetByIdAsync(5, It.IsAny<CancellationToken>())).ReturnsAsync(entity);
        var sut = new LeavePolicyRuleService(policyRuleRepo.Object, new Mock<ILeaveTypeRepository>().Object);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => sut.UpdateAsync(5, new UpdateLeavePolicyRuleRequestModel
        {
            AccrualRatePerPeriod = (decimal)rate,
            MaximumCarryForward = cap.HasValue ? (decimal)cap.Value : null,
            EffectiveFromDateUtc = new DateTime(2026, 1, 1),
        }));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo(expected));
            Assert.That(entity.AccrualRatePerPeriod, Is.EqualTo(1m), "unchanged");
        });
        policyRuleRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task CreateAsync_AllowsZeroRateAndZeroCap()
    {
        var policyRuleRepo = new Mock<ILeavePolicyRuleRepository>();
        var leaveTypeRepo = new Mock<ILeaveTypeRepository>();
        leaveTypeRepo.Setup(x => x.GetByIdAsync(3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LeaveType { Id = 3, OrganizationId = 1 });
        var sut = new LeavePolicyRuleService(policyRuleRepo.Object, leaveTypeRepo.Object);

        var result = await sut.CreateAsync(new CreateLeavePolicyRuleRequestModel
        {
            OrganizationId = 1,
            LeaveTypeId = 3,
            AccrualRatePerPeriod = 0m,
            MaximumCarryForward = 0m,
            EffectiveFromDateUtc = new DateTime(2026, 1, 1),
        });

        Assert.That(result.MaximumCarryForward, Is.EqualTo(0m));
    }
}
