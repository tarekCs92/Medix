using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Platform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMasterDrugTherapeuticClass : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "therapeutic_class",
                schema: "platform",
                table: "master_drugs",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true,
                collation: "Arabic_100_CI_AI");

            migrationBuilder.CreateIndex(
                name: "ix_master_drugs_therapeutic_class",
                schema: "platform",
                table: "master_drugs",
                column: "therapeutic_class");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_master_drugs_therapeutic_class",
                schema: "platform",
                table: "master_drugs");

            migrationBuilder.DropColumn(
                name: "therapeutic_class",
                schema: "platform",
                table: "master_drugs");
        }
    }
}
