namespace EMS.Application.DTOs.Leave;

/// <summary>B19: one manual opening, adjustment or reversal of a balance, for the "Changes made by leave administrators" list.</summary>
public class LeaveBalanceAdjustmentItemResponseModel
{
    /// <summary>For the reverse call only; never shown on screen.</summary>
    public long EntryId { get; set; }

    /// <summary>"ManualOpening", "Adjustment" or "Reversal".</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>For example "Adjusted".</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>The effective date.</summary>
    public DateOnly Date { get; set; }

    public string DateText { get; set; } = string.Empty;
    public decimal Amount { get; set; }

    /// <summary>For example "+7.60 hours".</summary>
    public string AmountText { get; set; } = string.Empty;

    public string? Reason { get; set; }

    /// <summary>The leave admin's name, or null when unknown (the screen shows "A leave administrator").</summary>
    public string? RecordedByName { get; set; }

    public string RecordedAtText { get; set; } = string.Empty;
    public bool IsReversed { get; set; }
    public string? ReversedOnText { get; set; }
    public bool CanReverse { get; set; }
    public string? CannotReverseReason { get; set; }
}
