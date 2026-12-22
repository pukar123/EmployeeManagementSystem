using EMS.Domain.DbModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EMS.Domain.Database.Configurations;

/// <summary>
/// B17: the append-only leave ledger. Filtered unique indexes allow one opening per balance, one Taken and one Refund
/// per request, and one entry of each type per balance and run. Check constraints keep each entry's sign and cause
/// right. The <see cref="AppendOnlyTriggerName"/> trigger (created by the migration) refuses UPDATE and DELETE; it is
/// declared here so EF Core saves without an OUTPUT clause.
/// <para>
/// B19 adds manual openings (8), adjustments (9) and reversals (10): a reversal points at the entry it reverses
/// (<see cref="ReversesIndexName"/> allows one reversal per entry), and types 8 to 10 need a written reason.
/// </para>
/// </summary>
public sealed class LeaveLedgerEntryConfiguration : IEntityTypeConfiguration<LeaveLedgerEntry>
{
    public const string TableName = "LeaveLedgerEntries";

    /// <summary>Listing and per-balance sum (B18).</summary>
    public const string BalanceDateIndexName = "IX_LeaveLedgerEntries_LeaveBalanceId_EffectiveDate";

    /// <summary>One opening per balance; the backfill maps a violation of it to a 409.</summary>
    public const string OpeningIndexName = "UX_LeaveLedgerEntries_Opening";

    /// <summary>At most one Taken and one Refund per request.</summary>
    public const string RequestIndexName = "UX_LeaveLedgerEntries_Request";

    /// <summary>One entry of each type per balance and run; the accrual run maps a violation of it to a 409.</summary>
    public const string RunIndexName = "UX_LeaveLedgerEntries_Run";

    /// <summary>B19: one reversal per entry; a second reversal (including a race) is mapped to a 409.</summary>
    public const string ReversesIndexName = "UX_LeaveLedgerEntries_Reverses";

    public const string EntryTypeCheckName = "CK_LeaveLedgerEntries_EntryType";
    public const string AmountSignCheckName = "CK_LeaveLedgerEntries_AmountSign";
    public const string CauseCheckName = "CK_LeaveLedgerEntries_Cause";
    public const string AccrualPeriodCheckName = "CK_LeaveLedgerEntries_AccrualPeriod";
    public const string ReversalCheckName = "CK_LeaveLedgerEntries_Reversal";
    public const string ReasonCheckName = "CK_LeaveLedgerEntries_Reason";

    /// <summary>The INSTEAD OF UPDATE, DELETE trigger; it raises error <see cref="AppendOnlyErrorNumber"/>.</summary>
    public const string AppendOnlyTriggerName = "TR_LeaveLedgerEntries_AppendOnly";

    public const int AppendOnlyErrorNumber = 51017;

    public const string EntryTypeCheckSql = "[EntryType] BETWEEN 1 AND 10";

    public const string AmountSignCheckSql =
        "[EntryType] = 1 OR ([EntryType] IN (2,4,5) AND [Amount] > 0) OR ([EntryType] IN (3,6) AND [Amount] < 0) OR ([EntryType] = 7 AND [Amount] <> 0) OR ([EntryType] IN (8,9,10) AND [Amount] <> 0)";

    public const string CauseCheckSql =
        "([EntryType] = 1 AND [LeaveRequestId] IS NULL AND [LeaveAccrualRunId] IS NULL) OR ([EntryType] IN (3,4) AND [LeaveRequestId] IS NOT NULL AND [LeaveAccrualRunId] IS NULL) OR ([EntryType] IN (2,5,6,7) AND [LeaveAccrualRunId] IS NOT NULL AND [LeaveRequestId] IS NULL) OR ([EntryType] IN (8,9,10) AND [LeaveRequestId] IS NULL AND [LeaveAccrualRunId] IS NULL)";

    /// <summary>B17 shapes, kept for the B19 migration's Down.</summary>
    public const string B17EntryTypeCheckSql = "[EntryType] BETWEEN 1 AND 7";

    public const string B17AmountSignCheckSql =
        "[EntryType] = 1 OR ([EntryType] IN (2,4,5) AND [Amount] > 0) OR ([EntryType] IN (3,6) AND [Amount] < 0) OR ([EntryType] = 7 AND [Amount] <> 0)";

    public const string B17CauseCheckSql =
        "([EntryType] = 1 AND [LeaveRequestId] IS NULL AND [LeaveAccrualRunId] IS NULL) OR ([EntryType] IN (3,4) AND [LeaveRequestId] IS NOT NULL AND [LeaveAccrualRunId] IS NULL) OR ([EntryType] IN (2,5,6,7) AND [LeaveAccrualRunId] IS NOT NULL AND [LeaveRequestId] IS NULL)";

    /// <summary>B19: a reversal always names the entry it reverses; no other type does.</summary>
    public const string ReversalCheckSql =
        "([EntryType] = 10 AND [ReversesEntryId] IS NOT NULL) OR ([EntryType] <> 10 AND [ReversesEntryId] IS NULL)";

    /// <summary>B19: manual openings, adjustments and reversals carry a reason of at least 10 characters.</summary>
    public const string ReasonCheckSql =
        "[EntryType] NOT IN (8,9,10) OR ([Reason] IS NOT NULL AND LEN(LTRIM([Reason])) >= 10)";

    public const string AccrualPeriodCheckSql =
        "[EntryType] <> 2 OR ([PeriodStartDate] IS NOT NULL AND [PeriodEndDate] IS NOT NULL AND [PeriodEndDate] >= [PeriodStartDate])";

    public const string OpeningIndexFilter = "[EntryType] = 1";
    public const string RequestIndexFilter = "[LeaveRequestId] IS NOT NULL";
    public const string RunIndexFilter = "[LeaveAccrualRunId] IS NOT NULL";
    public const string ReversesIndexFilter = "[ReversesEntryId] IS NOT NULL";

    public const int ReasonMaxLength = 500;

    public void Configure(EntityTypeBuilder<LeaveLedgerEntry> builder)
    {
        builder.ToTable(
            TableName,
            "org",
            t =>
            {
                t.HasTrigger(AppendOnlyTriggerName);
                t.HasCheckConstraint(EntryTypeCheckName, EntryTypeCheckSql);
                t.HasCheckConstraint(AmountSignCheckName, AmountSignCheckSql);
                t.HasCheckConstraint(CauseCheckName, CauseCheckSql);
                t.HasCheckConstraint(AccrualPeriodCheckName, AccrualPeriodCheckSql);
                t.HasCheckConstraint(ReversalCheckName, ReversalCheckSql);
                t.HasCheckConstraint(ReasonCheckName, ReasonCheckSql);
            });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.EntryType).HasConversion<int>();
        builder.Property(x => x.Source).HasConversion<int>();
        builder.Property(x => x.Amount).HasPrecision(10, 2);
        builder.Property(x => x.EffectiveDate).HasColumnType("date");
        builder.Property(x => x.PeriodStartDate).HasColumnType("date");
        builder.Property(x => x.PeriodEndDate).HasColumnType("date");
        builder.Property(x => x.InputsJson).HasMaxLength(2000);
        builder.Property(x => x.Note).HasMaxLength(500);
        builder.Property(x => x.Reason).HasMaxLength(ReasonMaxLength);

        builder.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(x => x.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.LeaveBalance)
            .WithMany()
            .HasForeignKey(x => x.LeaveBalanceId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Employee>()
            .WithMany()
            .HasForeignKey(x => x.EmployeeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<LeaveType>()
            .WithMany()
            .HasForeignKey(x => x.LeaveTypeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<LeaveRequest>()
            .WithMany()
            .HasForeignKey(x => x.LeaveRequestId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.LeaveAccrualRun)
            .WithMany()
            .HasForeignKey(x => x.LeaveAccrualRunId)
            .OnDelete(DeleteBehavior.Restrict);

        // B19: the reversed entry. Restrict, so an entry with a reversal can never be deleted (the trigger refuses
        // every delete anyway).
        builder.HasOne<LeaveLedgerEntry>()
            .WithMany()
            .HasForeignKey(x => x.ReversesEntryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.LeaveBalanceId, x.EffectiveDate, x.Id })
            .HasDatabaseName(BalanceDateIndexName);

        builder.HasIndex(x => x.LeaveBalanceId)
            .IsUnique()
            .HasFilter(OpeningIndexFilter)
            .HasDatabaseName(OpeningIndexName);

        builder.HasIndex(x => new { x.LeaveRequestId, x.EntryType })
            .IsUnique()
            .HasFilter(RequestIndexFilter)
            .HasDatabaseName(RequestIndexName);

        builder.HasIndex(x => new { x.LeaveBalanceId, x.LeaveAccrualRunId, x.EntryType })
            .IsUnique()
            .HasFilter(RunIndexFilter)
            .HasDatabaseName(RunIndexName);

        builder.HasIndex(x => x.ReversesEntryId)
            .IsUnique()
            .HasFilter(ReversesIndexFilter)
            .HasDatabaseName(ReversesIndexName);
    }
}
