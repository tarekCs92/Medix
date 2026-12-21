using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddProductTherapeuticClass : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "therapeutic_class",
                schema: "catalog",
                table: "products",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true,
                collation: "Arabic_100_CI_AI");

            migrationBuilder.CreateIndex(
                name: "ix_products_tenant_id_therapeutic_class",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "therapeutic_class" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_products_tenant_id_therapeutic_class",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "therapeutic_class",
                schema: "catalog",
                table: "products");
        }
    }
}
