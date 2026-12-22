namespace EMS.Application.DTOs.Leave;

/// <summary>One line of a B18 balance explanation: a date, a sentence, the signed amount and the running total.</summary>
public class LeaveBalanceExplanationLineResponseModel
{
    /// <summary>The entry's effective date (no time, no time-zone conversion).</summary>
    public DateOnly Date { get; set; }

    /// <summary>For example "31 October 2026".</summary>
    public string DateText { get; set; } = string.Empty;

    /// <summary>
    /// The entry type's name (Opening, Accrual, Taken, Refund, YearEndClose, CarryForward, Forfeit, ManualOpening,
    /// Adjustment, Reversal, or the synthetic NotYetItemised). A type EMS does not know is sent as "Change".
    /// </summary>
    public string EntryType { get; set; } = string.Empty;

    /// <summary>Short label, for example "Accrued" or "Given back".</summary>
    public string EntryLabel { get; set; } = string.Empty;

    /// <summary>The plain-English sentence. The sign is never in it (see <see cref="AmountText"/>).</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>Signed amount in the leave type's unit.</summary>
    public decimal Amount { get; set; }

    /// <summary>For example "+2.92 hours" or "-16.00 hours".</summary>
    public string AmountText { get; set; } = string.Empty;

    public decimal RunningTotal { get; set; }

    /// <summary>For example "76.00 hours".</summary>
    public string RunningTotalText { get; set; } = string.Empty;

    /// <summary>A note meant for people (the partial-refund note, or B19's "Reversed on …"), otherwise null.</summary>
    public string? Note { get; set; }

    /// <summary>B19: the reason a leave admin gave (manual openings, adjustments and reversals), otherwise null.</summary>
    public string? Reason { get; set; }
}
