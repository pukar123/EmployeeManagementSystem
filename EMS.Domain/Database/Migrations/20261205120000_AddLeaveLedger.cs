using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EMS.Domain.Database.Migrations
{
    /// <summary>
    /// B17: the append-only leave ledger <c>org.LeaveLedgerEntries</c> (filtered unique indexes, check constraints and an
    /// INSTEAD OF UPDATE, DELETE trigger that refuses any change), and <c>org.LeaveAccrualRuns.RecordsLedgerEntries</c>
    /// (default 0, so runs recorded before the ledger are never treated as ledger runs by the catch-up). There is no data
    /// step: opening entries are written by the admin-triggered backfill (<c>docs/leave-ledger-backfill.md</c>).
    /// </summary>
    public partial class AddLeaveLedger : Migration
    {
        private const string CreateAppendOnlyTriggerSql = """
            CREATE TRIGGER [org].[TR_LeaveLedgerEntries_AppendOnly]
            ON [org].[LeaveLedgerEntries]
            INSTEAD OF UPDATE, DELETE
            AS
            BEGIN
                SET NOCOUNT ON;
                THROW 51017, N'Leave ledger entries cannot be changed or deleted. Add a new entry instead.', 1;
            END
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "RecordsLedgerEntries",
                schema: "org",
                table: "LeaveAccrualRuns",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "LeaveLedgerEntries",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    LeaveBalanceId = table.Column<int>(type: "int", nullable: false),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    LeaveTypeId = table.Column<int>(type: "int", nullable: false),
                    EntryType = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: false),
                    EffectiveDate = table.Column<DateTime>(type: "date", nullable: false),
                    RecordedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Source = table.Column<int>(type: "int", nullable: false),
                    RecordedByUserId = table.Column<int>(type: "int", nullable: true),
                    LeaveRequestId = table.Column<int>(type: "int", nullable: true),
                    LeaveAccrualRunId = table.Column<int>(type: "int", nullable: true),
                    LeavePolicyRuleId = table.Column<int>(type: "int", nullable: true),
                    PeriodStartDate = table.Column<DateTime>(type: "date", nullable: true),
                    PeriodEndDate = table.Column<DateTime>(type: "date", nullable: true),
                    InputsJson = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaveLedgerEntries", x => x.Id);
                    table.CheckConstraint("CK_LeaveLedgerEntries_AccrualPeriod", "[EntryType] <> 2 OR ([PeriodStartDate] IS NOT NULL AND [PeriodEndDate] IS NOT NULL AND [PeriodEndDate] >= [PeriodStartDate])");
                    table.CheckConstraint("CK_LeaveLedgerEntries_AmountSign", "[EntryType] = 1 OR ([EntryType] IN (2,4,5) AND [Amount] > 0) OR ([EntryType] IN (3,6) AND [Amount] < 0) OR ([EntryType] = 7 AND [Amount] <> 0)");
                    table.CheckConstraint("CK_LeaveLedgerEntries_Cause", "([EntryType] = 1 AND [LeaveRequestId] IS NULL AND [LeaveAccrualRunId] IS NULL) OR ([EntryType] IN (3,4) AND [LeaveRequestId] IS NOT NULL AND [LeaveAccrualRunId] IS NULL) OR ([EntryType] IN (2,5,6,7) AND [LeaveAccrualRunId] IS NOT NULL AND [LeaveRequestId] IS NULL)");
                    table.CheckConstraint("CK_LeaveLedgerEntries_EntryType", "[EntryType] BETWEEN 1 AND 7");
                    table.ForeignKey(
                        name: "FK_LeaveLedgerEntries_Employees_EmployeeId",
                        column: x => x.EmployeeId,
                        principalSchema: "org",
                        principalTable: "Employees",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LeaveLedgerEntries_LeaveAccrualRuns_LeaveAccrualRunId",
                        column: x => x.LeaveAccrualRunId,
                        principalSchema: "org",
                        principalTable: "LeaveAccrualRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LeaveLedgerEntries_LeaveBalances_LeaveBalanceId",
                        column: x => x.LeaveBalanceId,
                        principalSchema: "org",
                        principalTable: "LeaveBalances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LeaveLedgerEntries_LeaveRequests_LeaveRequestId",
                        column: x => x.LeaveRequestId,
                        principalSchema: "org",
                        principalTable: "LeaveRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LeaveLedgerEntries_LeaveTypes_LeaveTypeId",
                        column: x => x.LeaveTypeId,
                        principalSchema: "org",
                        principalTable: "LeaveTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LeaveLedgerEntries_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalSchema: "org",
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LeaveLedgerEntries_EmployeeId",
                schema: "org",
                table: "LeaveLedgerEntries",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveLedgerEntries_LeaveAccrualRunId",
                schema: "org",
                table: "LeaveLedgerEntries",
                column: "LeaveAccrualRunId");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveLedgerEntries_LeaveBalanceId_EffectiveDate",
                schema: "org",
                table: "LeaveLedgerEntries",
                columns: new[] { "LeaveBalanceId", "EffectiveDate", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_LeaveLedgerEntries_LeaveTypeId",
                schema: "org",
                table: "LeaveLedgerEntries",
                column: "LeaveTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveLedgerEntries_OrganizationId",
                schema: "org",
                table: "LeaveLedgerEntries",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "UX_LeaveLedgerEntries_Opening",
                schema: "org",
                table: "LeaveLedgerEntries",
                column: "LeaveBalanceId",
                unique: true,
                filter: "[EntryType] = 1");

            migrationBuilder.CreateIndex(
                name: "UX_LeaveLedgerEntries_Request",
                schema: "org",
                table: "LeaveLedgerEntries",
                columns: new[] { "LeaveRequestId", "EntryType" },
                unique: true,
                filter: "[LeaveRequestId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_LeaveLedgerEntries_Run",
                schema: "org",
                table: "LeaveLedgerEntries",
                columns: new[] { "LeaveBalanceId", "LeaveAccrualRunId", "EntryType" },
                unique: true,
                filter: "[LeaveAccrualRunId] IS NOT NULL");

            // CREATE TRIGGER must be the only statement in its batch; EF Core sends each Sql() call as its own batch.
            migrationBuilder.Sql(CreateAppendOnlyTriggerSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Dropping the table also drops its trigger.
            migrationBuilder.DropTable(
                name: "LeaveLedgerEntries",
                schema: "org");

            migrationBuilder.DropColumn(
                name: "RecordsLedgerEntries",
                schema: "org",
                table: "LeaveAccrualRuns");
        }
    }
}
