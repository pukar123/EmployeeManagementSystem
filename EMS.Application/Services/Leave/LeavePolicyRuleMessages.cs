namespace EMS.Application.Services.Leave;

/// <summary>Messages for leave policy rule validation (B17 review C1).</summary>
public static class LeavePolicyRuleMessages
{
    public const string NegativeAccrualRate = "Accrual rate per period cannot be negative.";
    public const string NegativeCarryForwardCap = "Maximum carry forward cannot be negative. Leave it empty for no limit.";
}
