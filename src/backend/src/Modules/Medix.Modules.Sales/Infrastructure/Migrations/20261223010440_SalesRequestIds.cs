using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Sales.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SalesRequestIds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "client_request_id",
                schema: "sales",
                table: "sales_returns",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "client_request_id",
                schema: "sales",
                table: "sales_invoices",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_sales_returns_tenant_id_client_request_id",
                schema: "sales",
                table: "sales_returns",
                columns: new[] { "tenant_id", "client_request_id" },
                unique: true,
                filter: "client_request_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_sales_invoices_customer_id",
                schema: "sales",
                table: "sales_invoices",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_invoices_tenant_id_client_request_id",
                schema: "sales",
                table: "sales_invoices",
                columns: new[] { "tenant_id", "client_request_id" },
                unique: true,
                filter: "client_request_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_sales_returns_tenant_id_client_request_id",
                schema: "sales",
                table: "sales_returns");

            migrationBuilder.DropIndex(
                name: "ix_sales_invoices_customer_id",
                schema: "sales",
                table: "sales_invoices");

            migrationBuilder.DropIndex(
                name: "ix_sales_invoices_tenant_id_client_request_id",
                schema: "sales",
                table: "sales_invoices");

            migrationBuilder.DropColumn(
                name: "client_request_id",
                schema: "sales",
                table: "sales_returns");

            migrationBuilder.DropColumn(
                name: "client_request_id",
                schema: "sales",
                table: "sales_invoices");
        }
    }
}
