using System;
using EMS.Domain.Database.Configurations;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EMS.Domain.Database.Migrations
{
    /// <summary>
    /// B19: manual openings, adjustments and reversals on <c>org.LeaveLedgerEntries</c> (the <c>ReversesEntryId</c> and
    /// <c>Reason</c> columns, one reversal per entry, and check constraints for the new types), and voided runs on
    /// <c>org.LeaveAccrualRuns</c> (the void columns, a check constraint, and the two B12 unique indexes limited to live
    /// runs). There is no data step: existing rows are valid under the new constraints. The append-only trigger is not
    /// touched. <c>Down</c> refuses to run once any B19 row exists, because ledger rows cannot be deleted and would not
    /// fit the B17 constraints.
    /// </summary>
    public partial class AddLeaveAdjustmentsAndRunVoids : Migration
    {
        private const string Ledger = "LeaveLedgerEntries";
        private const string Runs = "LeaveAccrualRuns";
        private const string Schema = "org";

        private const string RefuseDownSql = """
            IF EXISTS (SELECT 1 FROM [org].[LeaveLedgerEntries] WHERE [EntryType] IN (8, 9, 10))
               OR EXISTS (SELECT 1 FROM [org].[LeaveAccrualRuns] WHERE [VoidedAtUtc] IS NOT NULL)
                THROW 51019, N'Leave adjustments or voided runs exist; this migration cannot be reverted because leave ledger entries cannot be deleted.', 1;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Ledger entries: the two new columns, the self foreign key and one reversal per entry.
            migrationBuilder.AddColumn<string>(
                name: "Reason",
                schema: Schema,
                table: Ledger,
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ReversesEntryId",
                schema: Schema,
                table: Ledger,
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: LeaveLedgerEntryConfiguration.ReversesIndexName,
                schema: Schema,
                table: Ledger,
                column: "ReversesEntryId",
                unique: true,
                filter: LeaveLedgerEntryConfiguration.ReversesIndexFilter);

            migrationBuilder.AddForeignKey(
                name: "FK_LeaveLedgerEntries_LeaveLedgerEntries_ReversesEntryId",
                schema: Schema,
                table: Ledger,
                column: "ReversesEntryId",
                principalSchema: Schema,
                principalTable: Ledger,
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // 2. Ledger check constraints: three widened for types 8 to 10, two new.
            migrationBuilder.DropCheckConstraint(
                name: LeaveLedgerEntryConfiguration.EntryTypeCheckName,
                schema: Schema,
                table: Ledger);

            migrationBuilder.DropCheckConstraint(
                name: LeaveLedgerEntryConfiguration.AmountSignCheckName,
                schema: Schema,
                table: Ledger);

            migrationBuilder.DropCheckConstraint(
                name: LeaveLedgerEntryConfiguration.CauseCheckName,
                schema: Schema,
                table: Ledger);

            migrationBuilder.AddCheckConstraint(
                name: LeaveLedgerEntryConfiguration.EntryTypeCheckName,
                schema: Schema,
                table: Ledger,
                sql: LeaveLedgerEntryConfiguration.EntryTypeCheckSql);

            migrationBuilder.AddCheckConstraint(
                name: LeaveLedgerEntryConfiguration.AmountSignCheckName,
                schema: Schema,
                table: Ledger,
                sql: LeaveLedgerEntryConfiguration.AmountSignCheckSql);

            migrationBuilder.AddCheckConstraint(
                name: LeaveLedgerEntryConfiguration.CauseCheckName,
                schema: Schema,
                table: Ledger,
                sql: LeaveLedgerEntryConfiguration.CauseCheckSql);

            migrationBuilder.AddCheckConstraint(
                name: LeaveLedgerEntryConfiguration.ReversalCheckName,
                schema: Schema,
                table: Ledger,
                sql: LeaveLedgerEntryConfiguration.ReversalCheckSql);

            migrationBuilder.AddCheckConstraint(
                name: LeaveLedgerEntryConfiguration.ReasonCheckName,
                schema: Schema,
                table: Ledger,
                sql: LeaveLedgerEntryConfiguration.ReasonCheckSql);

            // 3. Runs: the void columns and their check constraint.
            migrationBuilder.AddColumn<string>(
                name: "VoidReason",
                schema: Schema,
                table: Runs,
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "VoidedAtUtc",
                schema: Schema,
                table: Runs,
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VoidedByUserId",
                schema: Schema,
                table: Runs,
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: LeaveAccrualRunConfiguration.VoidCheckName,
                schema: Schema,
                table: Runs,
                sql: LeaveAccrualRunConfiguration.VoidCheckSql);

            // Review C1: a void and every save that depends on the run touch this row version.
            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: Schema,
                table: Runs,
                type: "rowversion",
                rowVersion: true,
                nullable: false);

            // 4. The B12 unique indexes cover live runs only, so a voided period can be run again.
            migrationBuilder.DropIndex(
                name: LeaveAccrualRunConfiguration.AccrualPeriodIndexName,
                schema: Schema,
                table: Runs);

            migrationBuilder.DropIndex(
                name: LeaveAccrualRunConfiguration.YearResetPeriodIndexName,
                schema: Schema,
                table: Runs);

            migrationBuilder.CreateIndex(
                name: LeaveAccrualRunConfiguration.AccrualPeriodIndexName,
                schema: Schema,
                table: Runs,
                columns: new[] { "OrganizationId", "LeaveTypeId", "RunKind", "PeriodStartDate" },
                unique: true,
                filter: LeaveAccrualRunConfiguration.AccrualPeriodIndexFilter);

            migrationBuilder.CreateIndex(
                name: LeaveAccrualRunConfiguration.YearResetPeriodIndexName,
                schema: Schema,
                table: Runs,
                columns: new[] { "OrganizationId", "RunKind", "PeriodStartDate" },
                unique: true,
                filter: LeaveAccrualRunConfiguration.YearResetPeriodIndexFilter);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Refuse first: B19 rows cannot be deleted (append-only trigger) and would break the B17 constraints.
            migrationBuilder.Sql(RefuseDownSql);

            migrationBuilder.DropIndex(
                name: LeaveAccrualRunConfiguration.AccrualPeriodIndexName,
                schema: Schema,
                table: Runs);

            migrationBuilder.DropIndex(
                name: LeaveAccrualRunConfiguration.YearResetPeriodIndexName,
                schema: Schema,
                table: Runs);

            migrationBuilder.CreateIndex(
                name: LeaveAccrualRunConfiguration.AccrualPeriodIndexName,
                schema: Schema,
                table: Runs,
                columns: new[] { "OrganizationId", "LeaveTypeId", "RunKind", "PeriodStartDate" },
                unique: true,
                filter: LeaveAccrualRunConfiguration.B12AccrualPeriodIndexFilter);

            migrationBuilder.CreateIndex(
                name: LeaveAccrualRunConfiguration.YearResetPeriodIndexName,
                schema: Schema,
                table: Runs,
                columns: new[] { "OrganizationId", "RunKind", "PeriodStartDate" },
                unique: true,
                filter: LeaveAccrualRunConfiguration.B12YearResetPeriodIndexFilter);

            migrationBuilder.DropCheckConstraint(
                name: LeaveAccrualRunConfiguration.VoidCheckName,
                schema: Schema,
                table: Runs);

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: Schema,
                table: Runs);

            migrationBuilder.DropColumn(
                name: "VoidReason",
                schema: Schema,
                table: Runs);

            migrationBuilder.DropColumn(
                name: "VoidedAtUtc",
                schema: Schema,
                table: Runs);

            migrationBuilder.DropColumn(
                name: "VoidedByUserId",
                schema: Schema,
                table: Runs);

            migrationBuilder.DropCheckConstraint(
                name: LeaveLedgerEntryConfiguration.ReasonCheckName,
                schema: Schema,
                table: Ledger);

            migrationBuilder.DropCheckConstraint(
                name: LeaveLedgerEntryConfiguration.ReversalCheckName,
                schema: Schema,
                table: Ledger);

            migrationBuilder.DropCheckConstraint(
                name: LeaveLedgerEntryConfiguration.EntryTypeCheckName,
                schema: Schema,
                table: Ledger);

            migrationBuilder.DropCheckConstraint(
                name: LeaveLedgerEntryConfiguration.AmountSignCheckName,
                schema: Schema,
                table: Ledger);

            migrationBuilder.DropCheckConstraint(
                name: LeaveLedgerEntryConfiguration.CauseCheckName,
                schema: Schema,
                table: Ledger);

            migrationBuilder.AddCheckConstraint(
                name: LeaveLedgerEntryConfiguration.EntryTypeCheckName,
                schema: Schema,
                table: Ledger,
                sql: LeaveLedgerEntryConfiguration.B17EntryTypeCheckSql);

            migrationBuilder.AddCheckConstraint(
                name: LeaveLedgerEntryConfiguration.AmountSignCheckName,
                schema: Schema,
                table: Ledger,
                sql: LeaveLedgerEntryConfiguration.B17AmountSignCheckSql);

            migrationBuilder.AddCheckConstraint(
                name: LeaveLedgerEntryConfiguration.CauseCheckName,
                schema: Schema,
                table: Ledger,
                sql: LeaveLedgerEntryConfiguration.B17CauseCheckSql);

            migrationBuilder.DropForeignKey(
                name: "FK_LeaveLedgerEntries_LeaveLedgerEntries_ReversesEntryId",
                schema: Schema,
                table: Ledger);

            migrationBuilder.DropIndex(
                name: LeaveLedgerEntryConfiguration.ReversesIndexName,
                schema: Schema,
                table: Ledger);

            migrationBuilder.DropColumn(
                name: "Reason",
                schema: Schema,
                table: Ledger);

            migrationBuilder.DropColumn(
                name: "ReversesEntryId",
                schema: Schema,
                table: Ledger);
        }
    }
}
