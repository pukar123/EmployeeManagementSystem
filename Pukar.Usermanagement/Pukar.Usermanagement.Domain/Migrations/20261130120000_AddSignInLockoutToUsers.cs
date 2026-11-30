using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Pukar.Usermanagement.Domain.Migrations
{
    /// <inheritdoc />
    public partial class AddSignInLockoutToUsers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FailedSignInCount",
                schema: "um",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "FailedSignInWindowStartUtc",
                schema: "um",
                table: "Users",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastFailedSignInAtUtc",
                schema: "um",
                table: "Users",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LockoutCount",
                schema: "um",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "LockoutEndUtc",
                schema: "um",
                table: "Users",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FailedSignInCount",
                schema: "um",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "FailedSignInWindowStartUtc",
                schema: "um",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LastFailedSignInAtUtc",
                schema: "um",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LockoutCount",
                schema: "um",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LockoutEndUtc",
                schema: "um",
                table: "Users");
        }
    }
}
