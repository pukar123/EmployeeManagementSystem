namespace EMS.Application.DTOs.Leave;

/// <summary>B19: reverse a manual opening or adjustment.</summary>
public class ReverseLeaveLedgerEntryRequestModel
{
    /// <summary>Why the entry is reversed (10 to 500 characters after trimming). The employee can see it.</summary>
    public string? Reason { get; set; }

    /// <summary>Must be true when the reversal would leave the balance below zero.</summary>
    public bool AllowNegativeBalance { get; set; }
}
