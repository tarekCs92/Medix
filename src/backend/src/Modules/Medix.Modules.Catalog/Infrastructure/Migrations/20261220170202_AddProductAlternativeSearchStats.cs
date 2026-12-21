using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddProductAlternativeSearchStats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "alternative_search_count",
                schema: "catalog",
                table: "products",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_alternative_searched_at",
                schema: "catalog",
                table: "products",
                type: "datetimeoffset(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_products_tenant_id_alternative_search_count_last_alternative_searched_at",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "alternative_search_count", "last_alternative_searched_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_products_tenant_id_alternative_search_count_last_alternative_searched_at",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "alternative_search_count",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "last_alternative_searched_at",
                schema: "catalog",
                table: "products");
        }
    }
}
