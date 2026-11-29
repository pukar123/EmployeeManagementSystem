using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EMS.Domain.Database.Migrations
{
    /// <summary>
    /// B12: records each accrual run (per organisation, leave type and period) and each leave-year reset (per
    /// organisation and leave-year start) in <c>org.LeaveAccrualRuns</c>, and adds an optimistic concurrency token to
    /// leave balances. Both changes are additive: SQL Server fills the rowversion for existing balances, and no run
    /// records are backfilled (existing data does not say which periods were accrued).
    /// </summary>
    public partial class AddLeaveAccrualRunsAndLeaveBalanceRowVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                schema: "org",
                table: "LeaveBalances",
                type: "rowversion",
                rowVersion: true,
                nullable: false);

            migrationBuilder.CreateTable(
                name: "LeaveAccrualRuns",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    LeaveTypeId = table.Column<int>(type: "int", nullable: true),
                    RunKind = table.Column<int>(type: "int", nullable: false),
                    AccrualFrequency = table.Column<int>(type: "int", nullable: true),
                    LeavePolicyRuleId = table.Column<int>(type: "int", nullable: true),
                    PeriodStartDate = table.Column<DateTime>(type: "date", nullable: false),
                    PeriodEndDate = table.Column<DateTime>(type: "date", nullable: false),
                    AsOfDate = table.Column<DateTime>(type: "date", nullable: false),
                    EmployeesProcessed = table.Column<int>(type: "int", nullable: false),
                    BalancesCreated = table.Column<int>(type: "int", nullable: false),
                    BalancesUpdated = table.Column<int>(type: "int", nullable: false),
                    CompletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedByUserId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaveAccrualRuns", x => x.Id);
                    table.CheckConstraint("CK_LeaveAccrualRuns_KindLeaveType", "([RunKind] = 1 AND [LeaveTypeId] IS NOT NULL) OR ([RunKind] = 2 AND [LeaveTypeId] IS NULL)");
                    table.CheckConstraint("CK_LeaveAccrualRuns_PeriodOrder", "[PeriodEndDate] >= [PeriodStartDate]");
                    table.ForeignKey(
                        name: "FK_LeaveAccrualRuns_LeaveTypes_LeaveTypeId",
                        column: x => x.LeaveTypeId,
                        principalSchema: "org",
                        principalTable: "LeaveTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LeaveAccrualRuns_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalSchema: "org",
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LeaveAccrualRuns_LeaveTypeId",
                schema: "org",
                table: "LeaveAccrualRuns",
                column: "LeaveTypeId");

            migrationBuilder.CreateIndex(
                name: "UX_LeaveAccrualRuns_Accrual_Period",
                schema: "org",
                table: "LeaveAccrualRuns",
                columns: new[] { "OrganizationId", "LeaveTypeId", "RunKind", "PeriodStartDate" },
                unique: true,
                filter: "[RunKind] = 1 AND [LeaveTypeId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_LeaveAccrualRuns_YearReset_Period",
                schema: "org",
                table: "LeaveAccrualRuns",
                columns: new[] { "OrganizationId", "RunKind", "PeriodStartDate" },
                unique: true,
                filter: "[RunKind] = 2 AND [LeaveTypeId] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LeaveAccrualRuns",
                schema: "org");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                schema: "org",
                table: "LeaveBalances");
        }
    }
}
