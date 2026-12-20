using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Sales.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSalesReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sales_returns",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    number = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Arabic_100_CI_AI"),
                    original_invoice_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    shift_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    cashier_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    customer_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    issued_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    total = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    refund_method = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Arabic_100_CI_AI"),
                    reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Arabic_100_CI_AI"),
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
                    table.PrimaryKey("pk_sales_returns", x => x.id);
                    table.CheckConstraint("ck_sales_returns_refund_method", "refund_method IN ('cash', 'card', 'credit')");
                });

            migrationBuilder.CreateTable(
                name: "sales_return_lines",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    return_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    original_line_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    product_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    batch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    unit_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    unit_factor = table.Column<int>(type: "int", nullable: false),
                    qty = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    qty_base = table.Column<int>(type: "int", nullable: false),
                    unit_price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    line_total = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    unit_cost_base = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    restock = table.Column<bool>(type: "bit", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    branch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    line_no = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales_return_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_sales_return_lines_sales_returns_return_id",
                        column: x => x.return_id,
                        principalSchema: "sales",
                        principalTable: "sales_returns",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payments_return_id",
                schema: "sales",
                table: "payments",
                column: "return_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_return_lines_original_line_id",
                schema: "sales",
                table: "sales_return_lines",
                column: "original_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_return_lines_product_id",
                schema: "sales",
                table: "sales_return_lines",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_return_lines_return_id",
                schema: "sales",
                table: "sales_return_lines",
                column: "return_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_return_lines_tenant_id",
                schema: "sales",
                table: "sales_return_lines",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_returns_branch_id_issued_at",
                schema: "sales",
                table: "sales_returns",
                columns: new[] { "branch_id", "issued_at" });

            migrationBuilder.CreateIndex(
                name: "ix_sales_returns_original_invoice_id",
                schema: "sales",
                table: "sales_returns",
                column: "original_invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_returns_shift_id",
                schema: "sales",
                table: "sales_returns",
                column: "shift_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_returns_tenant_id",
                schema: "sales",
                table: "sales_returns",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_returns_tenant_id_number",
                schema: "sales",
                table: "sales_returns",
                columns: new[] { "tenant_id", "number" },
                unique: true,
                filter: "is_deleted = 0");

            migrationBuilder.AddForeignKey(
                name: "fk_payments_sales_returns_return_id",
                schema: "sales",
                table: "payments",
                column: "return_id",
                principalSchema: "sales",
                principalTable: "sales_returns",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_payments_sales_returns_return_id",
                schema: "sales",
                table: "payments");

            migrationBuilder.DropTable(
                name: "sales_return_lines",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "sales_returns",
                schema: "sales");

            migrationBuilder.DropIndex(
                name: "ix_payments_return_id",
                schema: "sales",
                table: "payments");
        }
    }
}
