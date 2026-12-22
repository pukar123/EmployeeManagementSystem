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

    /// <summary>
    /// B19: when the run was voided (every entry it wrote was reversed), or null while it is live. A voided run is
    /// treated as if it never happened, so its period or leave year can be run again. A concurrency token, so two voids
    /// at the same moment cannot both save.
    /// </summary>
    public DateTime? VoidedAtUtc { get; set; }

    /// <summary>B19: User Management user id of the admin who voided the run. No foreign key (separate database).</summary>
    public int? VoidedByUserId { get; set; }

    /// <summary>B19: the written reason for the void (10 to 500 characters, trimmed).</summary>
    public string? VoidReason { get; set; }

    /// <summary>
    /// B19 (review C1): SQL Server rowversion. A void and every save that depends on the run (a catch-up written into
    /// it, or an accrual or adjustment that relies on it as the latest year reset) mark the run updated, so whichever
    /// saves second fails with a concurrency error (409) and nothing of it is saved.
    /// </summary>
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public Organization Organization { get; set; } = null!;
    public LeaveType? LeaveType { get; set; }
}
