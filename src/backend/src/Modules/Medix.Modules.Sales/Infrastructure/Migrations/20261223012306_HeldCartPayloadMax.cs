using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Sales.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class HeldCartPayloadMax : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "payload",
                schema: "sales",
                table: "held_carts",
                type: "nvarchar(max)",
                maxLength: 200,
                nullable: false,
                collation: "Arabic_100_CI_AI",
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldCollation: "Arabic_100_CI_AI");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "payload",
                schema: "sales",
                table: "held_carts",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                collation: "Arabic_100_CI_AI",
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldMaxLength: 200,
                oldCollation: "Arabic_100_CI_AI");
        }
    }
}
