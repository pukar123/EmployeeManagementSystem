namespace EMS.Domain.Enums;

/// <summary>Which part of EMS wrote a <see cref="DbModels.LeaveLedgerEntry"/> (B17). Stored as an int.</summary>
public enum LeaveLedgerSource
{
    /// <summary>The admin-triggered backfill (opening entries).</summary>
    Backfill = 1,

    /// <summary>A leave request approval.</summary>
    Approval = 2,

    /// <summary>A cancellation of approved leave.</summary>
    Cancellation = 3,

    /// <summary>An accrual run for the current period.</summary>
    AccrualRun = 4,

    /// <summary>An accrual for an earlier recorded period, for someone who started or returned since (catch-up).</summary>
    AccrualCatchUp = 5,

    /// <summary>A leave-year reset.</summary>
    YearReset = 6,
}
