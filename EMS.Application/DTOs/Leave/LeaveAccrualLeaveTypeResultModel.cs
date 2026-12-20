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

    /// <summary>Catch-up accrual entries this call wrote for this leave type (B17).</summary>
    public int CatchUpEntries { get; set; }

    /// <summary>
    /// Recorded periods skipped for catch-up because their policy rule no longer exists, e.g. "1–30 September 2026"
    /// (empty when none).
    /// </summary>
    public string CatchUpSkippedPeriods { get; set; } = string.Empty;
}
