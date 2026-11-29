using EMS.Domain.Enums;

namespace EMS.Application.DTOs.Leave;

/// <summary>What an accrual run did for one leave type (B12).</summary>
public class LeaveAccrualLeaveTypeResultModel
{
    public int LeaveTypeId { get; set; }
    public string LeaveTypeName { get; set; } = string.Empty;
    public AccrualFrequency AccrualFrequency { get; set; }

    /// <summary>The period accrued now, or the recorded period that was already accrued.</summary>
    public DateTime PeriodStartUtc { get; set; }

    public DateTime PeriodEndUtc { get; set; }
    public bool AlreadyAccrued { get; set; }

    /// <summary>When the earlier run for the recorded period finished (only when <see cref="AlreadyAccrued"/>).</summary>
    public DateTime? PreviousRunCompletedAtUtc { get; set; }

    public int BalancesCreated { get; set; }
    public int BalancesUpdated { get; set; }
}
