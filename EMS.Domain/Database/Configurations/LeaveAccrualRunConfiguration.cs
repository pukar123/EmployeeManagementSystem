using EMS.Domain.DbModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EMS.Domain.Database.Configurations;

/// <summary>
/// B12: one accrual record per organisation, leave type and period start, and one year-reset record per organisation
/// and leave-year start. Two filtered unique indexes are needed because a plain unique index on the nullable
/// <c>LeaveTypeId</c> would get EF Core's automatic <c>IS NOT NULL</c> filter and would not protect resets.
/// </summary>
public sealed class LeaveAccrualRunConfiguration : IEntityTypeConfiguration<LeaveAccrualRun>
{
    /// <summary>Unique index for accrual runs; the application maps a violation of it to a 409.</summary>
    public const string AccrualPeriodIndexName = "UX_LeaveAccrualRuns_Accrual_Period";

    /// <summary>Unique index for year resets; the application maps a violation of it to a 409.</summary>
    public const string YearResetPeriodIndexName = "UX_LeaveAccrualRuns_YearReset_Period";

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
            });

        builder.HasKey(x => x.Id);

        builder.Property(x => x.RunKind).HasConversion<int>();
        builder.Property(x => x.AccrualFrequency).HasConversion<int>();
        builder.Property(x => x.PeriodStartDate).HasColumnType("date");
        builder.Property(x => x.PeriodEndDate).HasColumnType("date");
        builder.Property(x => x.AsOfDate).HasColumnType("date");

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
            .HasFilter("[RunKind] = 1 AND [LeaveTypeId] IS NOT NULL")
            .HasDatabaseName(AccrualPeriodIndexName);

        builder.HasIndex(x => new { x.OrganizationId, x.RunKind, x.PeriodStartDate })
            .IsUnique()
            .HasFilter("[RunKind] = 2 AND [LeaveTypeId] IS NULL")
            .HasDatabaseName(YearResetPeriodIndexName);
    }
}
