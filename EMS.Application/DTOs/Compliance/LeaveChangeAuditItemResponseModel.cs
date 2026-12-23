namespace EMS.Application.DTOs.Compliance;

/// <summary>
/// B20 §6.2: one manual leave change or one voided run. Deliberately has no ids at all (AC-48). Reasons are shown in
/// full to admins only and are never logged.
/// </summary>
public sealed class LeaveChangeAuditItemResponseModel
{
    /// <summary>"Opening balance", "Adjustment", "Reversal" or "Run voided".</summary>
    public string KindLabel { get; set; } = string.Empty;

    /// <summary>"23 December 2026, 10:15 (UTC)".</summary>
    public string WhenText { get; set; } = string.Empty;

    /// <summary>The person who did it, by name, else their login's email, else "Unknown user". Never an id.</summary>
    public string RecordedByName { get; set; } = string.Empty;

    /// <summary>The balance's employee, or "Everyone in the run" for a void.</summary>
    public string EmployeeName { get; set; } = string.Empty;

    /// <summary>Null for a void.</summary>
    public string? EmployeeNumber { get; set; }

    /// <summary>The leave type, or "All leave types" for a voided year reset.</summary>
    public string LeaveTypeName { get; set; } = string.Empty;

    /// <summary>"+2.00 days"; null for a void.</summary>
    public string? AmountText { get; set; }

    /// <summary>The entry's effective date, or the run in words ("Accrual for 1–30 November 2026").</summary>
    public string EffectiveDateText { get; set; } = string.Empty;

    public string? Reason { get; set; }

    /// <summary>For a reversal: "Reverses a change recorded on 10 December 2026".</summary>
    public string? Note { get; set; }
}
