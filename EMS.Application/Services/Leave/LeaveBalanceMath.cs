using EMS.Domain.DbModels;

namespace EMS.Application.Services.Leave;

/// <summary>
/// The one place the available amount of a leave balance is worked out (B17). The sum of a balance's ledger entries
/// equals this amount.
/// </summary>
public static class LeaveBalanceMath
{
    /// <summary>Opening + accrued + adjusted + carry forward − used (not rounded).</summary>
    public static decimal Available(LeaveBalance balance)
        => balance.OpeningBalance
           + balance.AccruedAmount
           + balance.AdjustedAmount
           + balance.CarryForwardAmount
           - balance.UsedAmount;
}
