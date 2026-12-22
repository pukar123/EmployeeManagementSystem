namespace EMS.Application.DTOs.Leave;

/// <summary>B19: what voiding a run would do. Reading it writes nothing.</summary>
public class LeaveRunVoidPreviewResponseModel
{
    public string Title { get; set; } = string.Empty;
    public bool CanVoid { get; set; }

    /// <summary>Why the run can't be voided, or null.</summary>
    public string? BlockedReason { get; set; }

    public int EntriesToReverse { get; set; }
    public int BalancesAffected { get; set; }
    public int EmployeesAffected { get; set; }
    public int BalancesGoingNegative { get; set; }

    /// <summary>At most 20 balances that would go below zero.</summary>
    public List<LeaveRunVoidNegativeExampleResponseModel> NegativeExamples { get; set; } = [];

    /// <summary>For example "Takes back 87.60 hours of Annual leave from 3 employees."</summary>
    public string SummaryText { get; set; } = string.Empty;
}
