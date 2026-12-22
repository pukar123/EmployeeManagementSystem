using EMS.Domain.DbModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EMS.Domain.Database.Configurations;

/// <summary>
/// B12: one accrual record per organisation, leave type and period start, and one year-reset record per organisation
/// and leave-year start. Two filtered unique indexes are needed because a plain unique index on the nullable
/// <c>LeaveTypeId</c> would get EF Core's automatic <c>IS NOT NULL</c> filter and would not protect resets.
/// <para>
/// B19: both indexes cover live runs only (<c>[VoidedAtUtc] IS NULL</c>), so a voided run and one new run for the same
/// period can both exist, while two live runs for a period are still refused.
/// </para>
/// </summary>
public sealed class LeaveAccrualRunConfiguration : IEntityTypeConfiguration<LeaveAccrualRun>
{
    /// <summary>Unique index for accrual runs; the application maps a violation of it to a 409.</summary>
    public const string AccrualPeriodIndexName = "UX_LeaveAccrualRuns_Accrual_Period";

    /// <summary>Unique index for year resets; the application maps a violation of it to a 409.</summary>
    public const string YearResetPeriodIndexName = "UX_LeaveAccrualRuns_YearReset_Period";

    public const string AccrualPeriodIndexFilter = "[RunKind] = 1 AND [LeaveTypeId] IS NOT NULL AND [VoidedAtUtc] IS NULL";
    public const string YearResetPeriodIndexFilter = "[RunKind] = 2 AND [LeaveTypeId] IS NULL AND [VoidedAtUtc] IS NULL";

    /// <summary>B12 filters, kept for the B19 migration's Down.</summary>
    public const string B12AccrualPeriodIndexFilter = "[RunKind] = 1 AND [LeaveTypeId] IS NOT NULL";
    public const string B12YearResetPeriodIndexFilter = "[RunKind] = 2 AND [LeaveTypeId] IS NULL";

    /// <summary>B19: a void sets its time and reason together (the user id may be unknown).</summary>
    public const string VoidCheckName = "CK_LeaveAccrualRuns_Void";

    public const string VoidCheckSql =
        "([VoidedAtUtc] IS NULL AND [VoidedByUserId] IS NULL AND [VoidReason] IS NULL) OR ([VoidedAtUtc] IS NOT NULL AND [VoidReason] IS NOT NULL AND LEN(LTRIM([VoidReason])) >= 10)";

    public const int VoidReasonMaxLength = 500;

    public void Configure(EntityTypeBuilder<LeaveAccrualRun> builder)
    {
        builder.ToTable(
            "LeaveAccrualRuns",
            "org",
            t =>
            {
                t.HasCheckConstraint(
                    "CK_LeaveAccrualRuns_KindLeaveType",
                    "([RunKind] = 1 AND [LeaveTypeId] IS NOT NULL) OR ([RunKind] = 2 AND [LeaveTypeId] IS NULL)");
                t.HasCheckConstraint(
                    "CK_LeaveAccrualRuns_PeriodOrder",
                    "[PeriodEndDate] >= [PeriodStartDate]");
                t.HasCheckConstraint(VoidCheckName, VoidCheckSql);
            });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.RunKind).HasConversion<int>();
        builder.Property(x => x.AccrualFrequency).HasConversion<int>();
        builder.Property(x => x.PeriodStartDate).HasColumnType("date");
        builder.Property(x => x.PeriodEndDate).HasColumnType("date");
        builder.Property(x => x.AsOfDate).HasColumnType("date");

        // B19: the void's UPDATE is "... WHERE Id = @id AND VoidedAtUtc IS NULL", so a second void at the same moment fails.
        builder.Property(x => x.VoidedAtUtc).IsConcurrencyToken();
        builder.Property(x => x.VoidReason).HasMaxLength(VoidReasonMaxLength);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.Organization)
            .WithMany()
            .HasForeignKey(x => x.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.LeaveType)
            .WithMany()
            .HasForeignKey(x => x.LeaveTypeId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(x => new { x.OrganizationId, x.LeaveTypeId, x.RunKind, x.PeriodStartDate })
            .IsUnique()
            .HasFilter(AccrualPeriodIndexFilter)
            .HasDatabaseName(AccrualPeriodIndexName);

        builder.HasIndex(x => new { x.OrganizationId, x.RunKind, x.PeriodStartDate })
            .IsUnique()
            .HasFilter(YearResetPeriodIndexFilter)
            .HasDatabaseName(YearResetPeriodIndexName);
    }
}
