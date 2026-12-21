namespace EMS.Application.DTOs.Leave;

/// <summary>
/// B18 "Why is my balance this number?": the ledger entries behind one leave balance, in plain English, oldest first,
/// with a running total. Read only. It deliberately holds no ids of any kind (requirements §2.3): people are shown by
/// name and every amount also comes as ready-made text, so the web app does no rounding of its own.
/// </summary>
public class LeaveBalanceExplanationResponseModel
{
    public string EmployeeName { get; set; } = string.Empty;
    public string LeaveTypeName { get; set; } = string.Empty;

    /// <summary>"hours" or "days" (the leave type's current unit).</summary>
    public string UnitLabel { get; set; } = string.Empty;

    /// <summary>Ready, NoBalance, HistoryNotStarted or DoesNotAddUp (<see cref="Services.Leave.LeaveBalanceExplanationStatus"/>).</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Plain-English text for any status other than Ready; null for Ready.</summary>
    public string? Message { get; set; }

    /// <summary>The stored available amount (2 decimals).</summary>
    public decimal CurrentBalance { get; set; }
    public string CurrentBalanceText { get; set; } = string.Empty;

    /// <summary>The leave year shown.</summary>
    public LeaveBalanceExplanationYearResponseModel LeaveYear { get; set; } = new();

    /// <summary>Every leave year the caller can pick, newest first, ending with "All entries".</summary>
    public IReadOnlyList<LeaveBalanceExplanationYearResponseModel> LeaveYears { get; set; } =
        Array.Empty<LeaveBalanceExplanationYearResponseModel>();

    /// <summary>The sum of the entries before the first line shown (0 when nothing is folded in).</summary>
    public decimal BroughtForward { get; set; }

    /// <summary>The label of the "brought forward" first row, or null when that row is not shown.</summary>
    public string? BroughtForwardText { get; set; }

    /// <summary>The brought-forward amount as text (for example "34.92 hours"), or null when the row is not shown.</summary>
    public string? BroughtForwardAmountText { get; set; }

    public IReadOnlyList<LeaveBalanceExplanationLineResponseModel> Lines { get; set; } =
        Array.Empty<LeaveBalanceExplanationLineResponseModel>();

    /// <summary>The last running total, or <see cref="BroughtForward"/> when there are no lines.</summary>
    public decimal ClosingTotal { get; set; }
    public string ClosingTotalText { get; set; } = string.Empty;

    /// <summary>True when older lines were folded into <see cref="BroughtForward"/> to keep the response to 500 lines.</summary>
    public bool LinesTruncated { get; set; }
}
