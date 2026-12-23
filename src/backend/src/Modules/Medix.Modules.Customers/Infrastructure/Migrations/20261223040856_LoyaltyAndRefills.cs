using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Customers.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LoyaltyAndRefills : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "customer_refills",
                schema: "customers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    customer_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    product_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    unit_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    unit_factor = table.Column<int>(type: "int", nullable: false),
                    qty = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    qty_base = table.Column<int>(type: "int", nullable: false),
                    interval_days = table.Column<int>(type: "int", nullable: false),
                    next_due_on = table.Column<DateOnly>(type: "date", nullable: false),
                    last_dispensed_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    last_reminded_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Arabic_100_CI_AI"),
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
                    table.PrimaryKey("pk_customer_refills", x => x.id);
                    table.ForeignKey(
                        name: "fk_customer_refills_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "customers",
                        principalTable: "customers",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "loyalty_ledger",
                schema: "customers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    customer_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    entry_type = table.Column<string>(type: "nvarchar(24)", maxLength: 24, nullable: false, collation: "Arabic_100_CI_AI"),
                    points = table.Column<int>(type: "int", nullable: false),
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
                    table.PrimaryKey("pk_loyalty_ledger", x => x.id);
                    table.CheckConstraint("ck_loyalty_ledger_entry_type", "entry_type IN ('earn', 'redeem', 'return_reverse', 'redeem_refund', 'adjust')");
                    table.ForeignKey(
                        name: "fk_loyalty_ledger_customers_customer_id",
                        column: x => x.customer_id,
                        principalSchema: "customers",
                        principalTable: "customers",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_customer_refills_branch_id_customer_id_product_id",
                schema: "customers",
                table: "customer_refills",
                columns: new[] { "branch_id", "customer_id", "product_id" },
                unique: true,
                filter: "is_deleted = 0");

            migrationBuilder.CreateIndex(
                name: "ix_customer_refills_branch_id_next_due_on",
                schema: "customers",
                table: "customer_refills",
                columns: new[] { "branch_id", "next_due_on" });

            migrationBuilder.CreateIndex(
                name: "ix_customer_refills_customer_id",
                schema: "customers",
                table: "customer_refills",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_refills_tenant_id",
                schema: "customers",
                table: "customer_refills",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_loyalty_ledger_customer_id_branch_id_occurred_at",
                schema: "customers",
                table: "loyalty_ledger",
                columns: new[] { "customer_id", "branch_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_loyalty_ledger_doc_type_doc_id",
                schema: "customers",
                table: "loyalty_ledger",
                columns: new[] { "doc_type", "doc_id" });

            migrationBuilder.CreateIndex(
                name: "ix_loyalty_ledger_tenant_id",
                schema: "customers",
                table: "loyalty_ledger",
                column: "tenant_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "customer_refills",
                schema: "customers");

            migrationBuilder.DropTable(
                name: "loyalty_ledger",
                schema: "customers");
        }
    }
}
