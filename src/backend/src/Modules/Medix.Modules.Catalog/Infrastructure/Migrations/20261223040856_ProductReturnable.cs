using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProductReturnable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_returnable",
                schema: "catalog",
                table: "products",
                type: "bit",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_returnable",
                schema: "catalog",
                table: "products");
        }
    }
}
