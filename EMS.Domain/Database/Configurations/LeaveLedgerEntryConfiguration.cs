using EMS.Domain.DbModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EMS.Domain.Database.Configurations;

/// <summary>
/// B17: the append-only leave ledger. Filtered unique indexes allow one opening per balance, one Taken and one Refund
/// per request, and one entry of each type per balance and run. Check constraints keep each entry's sign and cause
/// right. The <see cref="AppendOnlyTriggerName"/> trigger (created by the migration) refuses UPDATE and DELETE; it is
/// declared here so EF Core saves without an OUTPUT clause.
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

    public const string EntryTypeCheckName = "CK_LeaveLedgerEntries_EntryType";
    public const string AmountSignCheckName = "CK_LeaveLedgerEntries_AmountSign";
    public const string CauseCheckName = "CK_LeaveLedgerEntries_Cause";
    public const string AccrualPeriodCheckName = "CK_LeaveLedgerEntries_AccrualPeriod";

    /// <summary>The INSTEAD OF UPDATE, DELETE trigger; it raises error <see cref="AppendOnlyErrorNumber"/>.</summary>
    public const string AppendOnlyTriggerName = "TR_LeaveLedgerEntries_AppendOnly";

    public const int AppendOnlyErrorNumber = 51017;

    public const string EntryTypeCheckSql = "[EntryType] BETWEEN 1 AND 7";

    public const string AmountSignCheckSql =
        "[EntryType] = 1 OR ([EntryType] IN (2,4,5) AND [Amount] > 0) OR ([EntryType] IN (3,6) AND [Amount] < 0) OR ([EntryType] = 7 AND [Amount] <> 0)";

    public const string CauseCheckSql =
        "([EntryType] = 1 AND [LeaveRequestId] IS NULL AND [LeaveAccrualRunId] IS NULL) OR ([EntryType] IN (3,4) AND [LeaveRequestId] IS NOT NULL AND [LeaveAccrualRunId] IS NULL) OR ([EntryType] IN (2,5,6,7) AND [LeaveAccrualRunId] IS NOT NULL AND [LeaveRequestId] IS NULL)";

    public const string AccrualPeriodCheckSql =
        "[EntryType] <> 2 OR ([PeriodStartDate] IS NOT NULL AND [PeriodEndDate] IS NOT NULL AND [PeriodEndDate] >= [PeriodStartDate])";

    public const string OpeningIndexFilter = "[EntryType] = 1";
    public const string RequestIndexFilter = "[LeaveRequestId] IS NOT NULL";
    public const string RunIndexFilter = "[LeaveAccrualRunId] IS NOT NULL";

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
    }
}
