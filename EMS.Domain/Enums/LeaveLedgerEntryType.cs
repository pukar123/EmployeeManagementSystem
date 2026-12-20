namespace EMS.Domain.Enums;

/// <summary>
/// What a <see cref="DbModels.LeaveLedgerEntry"/> records (B17). Stored as an int. Values 8 and above are reserved for
/// later adjustment and reversal entries (B19); add them only together with the check constraints in
/// <c>LeaveLedgerEntryConfiguration</c>.
/// </summary>
public enum LeaveLedgerEntryType
{
    /// <summary>The balance's available amount when the ledger started for it (backfill). May be 0 or negative.</summary>
    Opening = 1,

    /// <summary>Leave accrued for a period (positive), by an accrual run or a catch-up.</summary>
    Accrual = 2,

    /// <summary>Approved leave (negative).</summary>
    Taken = 3,

    /// <summary>Approved leave given back by a cancellation (positive).</summary>
    Refund = 4,

    /// <summary>The amount carried into a new leave year (positive), dated the first day of that year.</summary>
    CarryForward = 5,

    /// <summary>Closes the old leave year by taking out the carried amount (negative), dated its last day.</summary>
    YearEndClose = 6,

    /// <summary>
    /// Leave lost at a year reset: negative when above the carry-forward cap, positive when a deficit is written off.
    /// </summary>
    Forfeit = 7,
}
