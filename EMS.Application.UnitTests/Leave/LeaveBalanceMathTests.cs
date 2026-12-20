using EMS.Application.Mapping;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;

namespace EMS.Application.UnitTests.Leave;

/// <summary>
/// B17 L-U17: the available amount is worked out in one place (opening + accrued + adjusted + carry forward − used),
/// and the balance response uses it.
/// </summary>
public class LeaveBalanceMathTests
{
    [Test]
    public void L_U17_Available_IsOpeningPlusAccruedPlusAdjustedPlusCarryMinusUsed()
    {
        var balance = new LeaveBalance
        {
            OpeningBalance = 1.5m,
            AccruedAmount = 10m,
            AdjustedAmount = -0.25m,
            CarryForwardAmount = 4m,
            UsedAmount = 3.125m,
        };

        Assert.Multiple(() =>
        {
            Assert.That(LeaveBalanceMath.Available(balance), Is.EqualTo(12.125m), "not rounded");
            Assert.That(LeaveMapper.ToResponse(balance).AvailableAmount, Is.EqualTo(12.12m), "the response rounds it (to even)");
        });
    }
}
