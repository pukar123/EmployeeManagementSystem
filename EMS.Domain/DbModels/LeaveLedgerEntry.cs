using EMS.Domain.Enums;

namespace EMS.Domain.DbModels;

/// <summary>
/// One dated, signed change to a leave balance (B17). Entries are never changed or deleted: the application can only
/// add them (<c>ILeaveLedgerRepository</c>) and a SQL Server trigger refuses any UPDATE or DELETE. Every entry is saved
/// in the same <c>SaveChanges</c> as the balance change it explains, so the sum of a balance's entries equals its
/// available amount (opening + accrued + adjusted + carry forward − used).
/// </summary>
public class LeaveLedgerEntry
{
    public long Id { get; set; }
    public int OrganizationId { get; set; }

    /// <summary>The balance this entry belongs to. Set through <see cref="LeaveBalance"/> for a balance created in the same save.</summary>
    public int LeaveBalanceId { get; set; }

    /// <summary>Copied from the balance, so later queries need no join.</summary>
    public int EmployeeId { get; set; }

    /// <summary>Copied from the balance, so later queries need no join.</summary>
    public int LeaveTypeId { get; set; }

    public LeaveLedgerEntryType EntryType { get; set; }

    /// <summary>Signed amount in the leave type's unit: positive adds leave, negative removes it.</summary>
    public decimal Amount { get; set; }

    /// <summary>The (UTC) date the change applies to the balance.</summary>
    public DateTime EffectiveDate { get; set; }

    /// <summary>Server UTC time of the save that wrote the entry.</summary>
    public DateTime RecordedAtUtc { get; set; }

    public LeaveLedgerSource Source { get; set; }

    /// <summary>User Management user id of the caller, when known. No foreign key (separate database).</summary>
    public int? RecordedByUserId { get; set; }

    /// <summary>The request approved or cancelled (Taken and Refund only).</summary>
    public int? LeaveRequestId { get; set; }

    /// <summary>The accrual run (Accrual, also for a catch-up: the period's own run) or year reset (the reset entries).</summary>
    public int? LeaveAccrualRunId { get; set; }

    /// <summary>The policy rule used. History only, so no foreign key (rules can be deleted).</summary>
    public int? LeavePolicyRuleId { get; set; }

    /// <summary>The accrual period (Accrual only).</summary>
    public DateTime? PeriodStartDate { get; set; }

    /// <summary>The accrual period (Accrual only).</summary>
    public DateTime? PeriodEndDate { get; set; }

    /// <summary>A JSON snapshot of the inputs used (camelCase, with <c>"v": 1</c>).</summary>
    public string? InputsJson { get; set; }

    /// <summary>A plain-English note, for example when a refund could only be partly restored.</summary>
    public string? Note { get; set; }

    /// <summary>
    /// B19: the entry this one reverses (<see cref="LeaveLedgerEntryType.Reversal"/> only, required there). A filtered
    /// unique index allows one reversal per entry.
    /// </summary>
    public long? ReversesEntryId { get; set; }

    /// <summary>
    /// B19: the written reason a person gave (manual openings, adjustments and reversals only; 10 to 500 characters,
    /// trimmed). Kept apart from <see cref="Note"/>, which holds system notes. Shown to the employee.
    /// </summary>
    public string? Reason { get; set; }

    public LeaveBalance LeaveBalance { get; set; } = null!;
    public LeaveAccrualRun? LeaveAccrualRun { get; set; }
}
