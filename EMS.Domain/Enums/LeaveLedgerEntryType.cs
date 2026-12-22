namespace EMS.Domain.Enums;

/// <summary>
/// What a <see cref="DbModels.LeaveLedgerEntry"/> records (B17). Stored as an int. Values 8 to 10 were added by B19
/// (manual openings, adjustments and reversals); add a new value only together with the check constraints in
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

    /// <summary>
    /// B19: leave brought in from outside EMS, entered by a leave admin with a reason. Added to the balance (never
    /// "set to"); positive or negative, never 0. Not the same as <see cref="Opening"/>, which only the backfill writes.
    /// </summary>
    ManualOpening = 8,

    /// <summary>B19: a correction up or down by a leave admin, with a reason. Positive or negative, never 0.</summary>
    Adjustment = 9,

    /// <summary>
    /// B19: the exact negative of an earlier entry (<see cref="DbModels.LeaveLedgerEntry.ReversesEntryId"/>), written
    /// by a leave admin's "Reverse" or by voiding an accrual run or year reset. An entry is reversed at most once.
    /// </summary>
    Reversal = 10,
}
