using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Treasury.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialTreasury : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "treasury");

            migrationBuilder.CreateTable(
                name: "shifts",
                schema: "treasury",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    number = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Arabic_100_CI_AI"),
                    user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    terminal_name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true, collation: "Arabic_100_CI_AI"),
                    opened_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    opening_cash = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    closed_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    expected_cash = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    counted_cash = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    difference = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Arabic_100_CI_AI"),
                    notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Arabic_100_CI_AI"),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    created_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    updated_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    is_deleted = table.Column<bool>(type: "bit", nullable: false),
                    origin_node_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    row_version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    branch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shifts", x => x.id);
                    table.CheckConstraint("ck_shifts_status", "status IN ('open', 'closed')");
                });

            migrationBuilder.CreateTable(
                name: "cash_movements",
                schema: "treasury",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    shift_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    type = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false, collation: "Arabic_100_CI_AI"),
                    method = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Arabic_100_CI_AI"),
                    amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    doc_type = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Arabic_100_CI_AI"),
                    doc_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true, collation: "Arabic_100_CI_AI"),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    branch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    created_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    origin_node_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    row_version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cash_movements", x => x.id);
                    table.CheckConstraint("ck_cash_movements_method", "method IN ('cash', 'card', 'wallet')");
                    table.CheckConstraint("ck_cash_movements_type", "type IN ('sale', 'sale_return', 'customer_payment', 'supplier_payment', 'purchase_cash', 'expense', 'income', 'deposit')");
                    table.ForeignKey(
                        name: "fk_cash_movements_shifts_shift_id",
                        column: x => x.shift_id,
                        principalSchema: "treasury",
                        principalTable: "shifts",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_cash_movements_branch_id_occurred_at",
                schema: "treasury",
                table: "cash_movements",
                columns: new[] { "branch_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_cash_movements_doc_type_doc_id",
                schema: "treasury",
                table: "cash_movements",
                columns: new[] { "doc_type", "doc_id" });

            migrationBuilder.CreateIndex(
                name: "ix_cash_movements_shift_id",
                schema: "treasury",
                table: "cash_movements",
                column: "shift_id");

            migrationBuilder.CreateIndex(
                name: "ix_cash_movements_tenant_id",
                schema: "treasury",
                table: "cash_movements",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_shifts_branch_id_opened_at",
                schema: "treasury",
                table: "shifts",
                columns: new[] { "branch_id", "opened_at" });

            migrationBuilder.CreateIndex(
                name: "ix_shifts_tenant_id",
                schema: "treasury",
                table: "shifts",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_shifts_tenant_id_branch_id_user_id",
                schema: "treasury",
                table: "shifts",
                columns: new[] { "tenant_id", "branch_id", "user_id" },
                unique: true,
                filter: "[status] = N'open' AND [is_deleted] = 0");

            migrationBuilder.CreateIndex(
                name: "ix_shifts_tenant_id_number",
                schema: "treasury",
                table: "shifts",
                columns: new[] { "tenant_id", "number" },
                unique: true,
                filter: "is_deleted = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cash_movements",
                schema: "treasury");

            migrationBuilder.DropTable(
                name: "shifts",
                schema: "treasury");
        }
    }
}
