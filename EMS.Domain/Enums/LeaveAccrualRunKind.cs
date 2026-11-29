namespace EMS.Domain.Enums;

/// <summary>What a <see cref="DbModels.LeaveAccrualRun"/> records (B12). Stored as an int.</summary>
public enum LeaveAccrualRunKind
{
    /// <summary>An accrual run for one leave type and period.</summary>
    Accrual = 1,

    /// <summary>A leave-year reset for the whole organisation (no leave type).</summary>
    YearReset = 2,
}
