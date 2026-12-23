using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ManagerPinAndActivityLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "pin_failures",
                schema: "identity",
                table: "users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "pin_hash",
                schema: "identity",
                table: "users",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true,
                collation: "Arabic_100_CI_AI");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "pin_lockout_end",
                schema: "identity",
                table: "users",
                type: "datetimeoffset(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "activity_log",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    action = table.Column<string>(type: "nvarchar(48)", maxLength: 48, nullable: false, collation: "Arabic_100_CI_AI"),
                    occurred_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    approved_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    doc_type = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true, collation: "Arabic_100_CI_AI"),
                    doc_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    doc_number = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Arabic_100_CI_AI"),
                    details = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Arabic_100_CI_AI"),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    branch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    created_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    origin_node_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    row_version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_activity_log", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_activity_log_tenant_id",
                schema: "identity",
                table: "activity_log",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_activity_log_tenant_id_occurred_at",
                schema: "identity",
                table: "activity_log",
                columns: new[] { "tenant_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_activity_log_user_id_occurred_at",
                schema: "identity",
                table: "activity_log",
                columns: new[] { "user_id", "occurred_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "activity_log",
                schema: "identity");

            migrationBuilder.DropColumn(
                name: "pin_failures",
                schema: "identity",
                table: "users");

            migrationBuilder.DropColumn(
                name: "pin_hash",
                schema: "identity",
                table: "users");

            migrationBuilder.DropColumn(
                name: "pin_lockout_end",
                schema: "identity",
                table: "users");
        }
    }
}
