using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Sales.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LoyaltyAndDelivery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_returns_refund_method",
                schema: "sales",
                table: "sales_returns");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_payments_method",
                schema: "sales",
                table: "payments");

            migrationBuilder.AddColumn<decimal>(
                name: "loyalty_discount",
                schema: "sales",
                table: "sales_invoices",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "loyalty_points_earned",
                schema: "sales",
                table: "sales_invoices",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "loyalty_points_redeemed",
                schema: "sales",
                table: "sales_invoices",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "delivery_orders",
                schema: "sales",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    customer_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    contact_name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true, collation: "Arabic_100_CI_AI"),
                    phone = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Arabic_100_CI_AI"),
                    address = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false, collation: "Arabic_100_CI_AI"),
                    courier_name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true, collation: "Arabic_100_CI_AI"),
                    delivery_fee = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Arabic_100_CI_AI"),
                    notes = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true, collation: "Arabic_100_CI_AI"),
                    dispatched_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    collected_method = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true, collation: "Arabic_100_CI_AI"),
                    collected_amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    collected_shift_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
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
                    table.PrimaryKey("pk_delivery_orders", x => x.id);
                    table.CheckConstraint("ck_delivery_orders_status", "status IN ('preparing', 'out', 'delivered', 'returned')");
                    table.ForeignKey(
                        name: "fk_delivery_orders_sales_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalSchema: "sales",
                        principalTable: "sales_invoices",
                        principalColumn: "id");
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_returns_refund_method",
                schema: "sales",
                table: "sales_returns",
                sql: "refund_method IN ('cash', 'card', 'credit', 'cod')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_payments_method",
                schema: "sales",
                table: "payments",
                sql: "method IN ('cash', 'card', 'wallet', 'credit', 'cod')");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_orders_branch_id_phone",
                schema: "sales",
                table: "delivery_orders",
                columns: new[] { "branch_id", "phone" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_orders_branch_id_status_created_at",
                schema: "sales",
                table: "delivery_orders",
                columns: new[] { "branch_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_delivery_orders_invoice_id",
                schema: "sales",
                table: "delivery_orders",
                column: "invoice_id",
                unique: true,
                filter: "is_deleted = 0");

            migrationBuilder.CreateIndex(
                name: "ix_delivery_orders_tenant_id",
                schema: "sales",
                table: "delivery_orders",
                column: "tenant_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "delivery_orders",
                schema: "sales");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_returns_refund_method",
                schema: "sales",
                table: "sales_returns");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_payments_method",
                schema: "sales",
                table: "payments");

            migrationBuilder.DropColumn(
                name: "loyalty_discount",
                schema: "sales",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "loyalty_points_earned",
                schema: "sales",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "loyalty_points_redeemed",
                schema: "sales",
                table: "sales_invoices");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_returns_refund_method",
                schema: "sales",
                table: "sales_returns",
                sql: "refund_method IN ('cash', 'card', 'credit')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_payments_method",
                schema: "sales",
                table: "payments",
                sql: "method IN ('cash', 'card', 'wallet', 'credit')");
        }
    }
}
