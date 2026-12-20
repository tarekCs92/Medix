using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Purchasing.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPurchaseReturns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "purchase_returns",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    number = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Arabic_100_CI_AI"),
                    supplier_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    original_invoice_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    return_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Arabic_100_CI_AI"),
                    total = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    settlement = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Arabic_100_CI_AI"),
                    posted_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    posted_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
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
                    table.PrimaryKey("pk_purchase_returns", x => x.id);
                    table.CheckConstraint("ck_purchase_returns_settlement", "settlement IN ('credit_note', 'cash')");
                    table.CheckConstraint("ck_purchase_returns_status", "status IN ('draft', 'posted', 'cancelled')");
                    table.ForeignKey(
                        name: "fk_purchase_returns_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalSchema: "purchasing",
                        principalTable: "suppliers",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "purchase_return_lines",
                schema: "purchasing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    purchase_return_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    product_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    batch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    unit_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    unit_factor = table.Column<int>(type: "int", nullable: false),
                    qty = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    unit_cost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    line_total = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Arabic_100_CI_AI"),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    branch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    line_no = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_return_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_purchase_return_lines_purchase_returns_purchase_return_id",
                        column: x => x.purchase_return_id,
                        principalSchema: "purchasing",
                        principalTable: "purchase_returns",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_return_lines_product_id",
                schema: "purchasing",
                table: "purchase_return_lines",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_return_lines_purchase_return_id",
                schema: "purchasing",
                table: "purchase_return_lines",
                column: "purchase_return_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_return_lines_tenant_id",
                schema: "purchasing",
                table: "purchase_return_lines",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_returns_branch_id_return_date",
                schema: "purchasing",
                table: "purchase_returns",
                columns: new[] { "branch_id", "return_date" });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_returns_supplier_id",
                schema: "purchasing",
                table: "purchase_returns",
                column: "supplier_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_returns_tenant_id",
                schema: "purchasing",
                table: "purchase_returns",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_purchase_returns_tenant_id_number",
                schema: "purchasing",
                table: "purchase_returns",
                columns: new[] { "tenant_id", "number" },
                unique: true,
                filter: "is_deleted = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "purchase_return_lines",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "purchase_returns",
                schema: "purchasing");
        }
    }
}
