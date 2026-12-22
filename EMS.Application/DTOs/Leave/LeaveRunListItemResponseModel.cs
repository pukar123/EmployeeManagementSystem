namespace EMS.Application.DTOs.Leave;

/// <summary>B19: one accrual run or year reset in the runs list.</summary>
public class LeaveRunListItemResponseModel
{
    /// <summary>For the preview and void calls only; never shown on screen.</summary>
    public int RunId { get; set; }

    /// <summary>"Accrual" or "YearReset".</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>For example "Accrual — Annual leave, 1–31 October 2026".</summary>
    public string Title { get; set; } = string.Empty;

    public string CompletedAtText { get; set; } = string.Empty;
    public int EntriesCount { get; set; }
    public int BalancesAffected { get; set; }

    /// <summary>"Live", "Voided" or "BeforeLedger".</summary>
    public string Status { get; set; } = string.Empty;

    public string? VoidedAtText { get; set; }
    public string? VoidReason { get; set; }
    public bool CanVoid { get; set; }
    public string? CannotVoidReason { get; set; }
}
