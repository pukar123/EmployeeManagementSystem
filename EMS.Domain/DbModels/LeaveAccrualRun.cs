using EMS.Domain.Enums;

namespace EMS.Domain.DbModels;

/// <summary>
/// A finished accrual run for one leave type and period, or a finished leave-year reset for an organisation (B12).
/// The record is saved in the same <c>SaveChanges</c> as the balance changes it describes, so it exists only when
/// they were saved. Filtered unique indexes stop the same period being recorded twice.
/// </summary>
public class LeaveAccrualRun
{
    public int Id { get; set; }
    public int OrganizationId { get; set; }

    /// <summary>Required for <see cref="LeaveAccrualRunKind.Accrual"/>; null for <see cref="LeaveAccrualRunKind.YearReset"/>.</summary>
    public int? LeaveTypeId { get; set; }

    public LeaveAccrualRunKind RunKind { get; set; }

    /// <summary>The rule's frequency when the run happened (null for a year reset). For explanation only.</summary>
    public AccrualFrequency? AccrualFrequency { get; set; }

    /// <summary>The policy rule used (null for a year reset). History only, so no foreign key.</summary>
    public int? LeavePolicyRuleId { get; set; }

    public DateTime PeriodStartDate { get; set; }
    public DateTime PeriodEndDate { get; set; }

    /// <summary>The as-of date (accrual) or leave-year start (reset) the caller sent.</summary>
    public DateTime AsOfDate { get; set; }

    public int EmployeesProcessed { get; set; }
    public int BalancesCreated { get; set; }

    /// <summary>Balances accrued (accrual) or balances reset (year reset).</summary>
    public int BalancesUpdated { get; set; }

    public DateTime CompletedAtUtc { get; set; }

    /// <summary>User Management user id of the caller, when known. No foreign key (separate database).</summary>
    public int? CompletedByUserId { get; set; }

    /// <summary>
    /// True when this run wrote leave ledger entries (B17 and later). Runs recorded before the ledger, and the records
    /// inserted by <c>docs/leave-accrual-runs-backfill.md</c>, keep false (the column defaults to 0), so the per-employee
    /// catch-up never treats their periods as missed.
    /// </summary>
    public bool RecordsLedgerEntries { get; set; }

    public Organization Organization { get; set; } = null!;
    public LeaveType? LeaveType { get; set; }
}
