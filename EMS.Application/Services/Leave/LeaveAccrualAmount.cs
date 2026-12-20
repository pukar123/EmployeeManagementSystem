using EMS.Domain.DbModels;

namespace EMS.Application.Services.Leave;

/// <summary>
/// One employee's accrual for one period with the B12 formula (unchanged by B17): the rule's rate, prorated by the days
/// from <see cref="Employee.DateJoined"/> to the as-of date when proration is on and that is less than the as-of month.
/// The same formula is used for Yearly rules (B12 review C4; B42 will change it). Rounding is
/// <c>decimal.Round(x, 2)</c> (to even), as before.
/// </summary>
public readonly record struct LeaveAccrualAmount(decimal Amount, int DaysInMonth, int WorkedDays, bool Prorated)
{
    /// <summary>The B12 accrual for <paramref name="dateJoined"/> as of <paramref name="asOfDate"/>.</summary>
    public static LeaveAccrualAmount B12(LeavePolicyRule rule, DateTime dateJoined, DateTime asOfDate)
    {
        var daysInMonth = DateTime.DaysInMonth(asOfDate.Year, asOfDate.Month);
        var workedDays = Math.Clamp((asOfDate.Date - dateJoined.Date).Days + 1, 0, daysInMonth);
        if (rule.EnableProration && workedDays < daysInMonth)
        {
            return new LeaveAccrualAmount(
                decimal.Round(rule.AccrualRatePerPeriod * workedDays / daysInMonth, 2),
                daysInMonth,
                workedDays,
                Prorated: true);
        }

        return new LeaveAccrualAmount(rule.AccrualRatePerPeriod, daysInMonth, workedDays, Prorated: false);
    }
}
