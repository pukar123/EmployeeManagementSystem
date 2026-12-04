namespace EMS.Application.DTOs.Leave;

public class LeaveAccrualRunResultResponseModel
{
    public int OrganizationId { get; set; }
    public DateTime AsOfUtc { get; set; }

    /// <summary>Active employees considered by this call.</summary>
    public int EmployeesProcessed { get; set; }

    /// <summary>Balances this call created (0 when everything was already accrued).</summary>
    public int BalancesCreated { get; set; }

    /// <summary>Balances this call accrued (0 when everything was already accrued).</summary>
    public int BalancesUpdated { get; set; }

    /// <summary>True when nothing was accrued because every leave type was already accrued for its period (B12).</summary>
    public bool AlreadyAccrued { get; set; }

    /// <summary>
    /// Employees who started or returned after an earlier recorded period of this leave year and were accrued for it by
    /// this call (B17 catch-up). 0 when nobody was missing.
    /// </summary>
    public int EmployeesCaughtUp { get; set; }

    public string Message { get; set; } = string.Empty;

    /// <summary>One entry per leave type with a rule in effect on the as-of date.</summary>
    public IReadOnlyList<LeaveAccrualLeaveTypeResultModel> LeaveTypes { get; set; } = [];
}
