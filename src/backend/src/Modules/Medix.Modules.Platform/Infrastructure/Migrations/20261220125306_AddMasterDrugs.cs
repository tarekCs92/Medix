using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Platform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMasterDrugs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "master_drugs",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    code = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Arabic_100_CI_AI"),
                    trade_name_en = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Arabic_100_CI_AI"),
                    trade_name_ar = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Arabic_100_CI_AI"),
                    generic_name = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false, collation: "Arabic_100_CI_AI"),
                    strength = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true, collation: "Arabic_100_CI_AI"),
                    dosage_form = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true, collation: "Arabic_100_CI_AI"),
                    manufacturer = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Arabic_100_CI_AI"),
                    pack_description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Arabic_100_CI_AI"),
                    units_template = table.Column<string>(type: "nvarchar(max)", maxLength: 200, nullable: false, collation: "Arabic_100_CI_AI"),
                    official_price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    product_type = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Arabic_100_CI_AI"),
                    requires_prescription = table.Column<bool>(type: "bit", nullable: false),
                    eda_reg_no = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Arabic_100_CI_AI"),
                    is_active = table.Column<bool>(type: "bit", nullable: false),
                    search_text = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false, collation: "Arabic_100_CI_AI"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    created_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    updated_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    origin_node_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    row_version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_master_drugs", x => x.id);
                    table.CheckConstraint("ck_master_drugs_product_type", "product_type IN ('drug', 'cosmetic', 'supplement', 'device', 'other')");
                });

            migrationBuilder.CreateTable(
                name: "master_drug_barcodes",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    master_drug_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    barcode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Arabic_100_CI_AI"),
                    unit_factor = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_master_drug_barcodes", x => x.id);
                    table.CheckConstraint("ck_master_drug_barcodes_unit_factor", "unit_factor >= 1");
                    table.ForeignKey(
                        name: "fk_master_drug_barcodes_master_drugs_master_drug_id",
                        column: x => x.master_drug_id,
                        principalSchema: "platform",
                        principalTable: "master_drugs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_master_drug_barcodes_barcode",
                schema: "platform",
                table: "master_drug_barcodes",
                column: "barcode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_master_drug_barcodes_master_drug_id",
                schema: "platform",
                table: "master_drug_barcodes",
                column: "master_drug_id");

            migrationBuilder.CreateIndex(
                name: "ix_master_drugs_code",
                schema: "platform",
                table: "master_drugs",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_master_drugs_search_text",
                schema: "platform",
                table: "master_drugs",
                column: "search_text");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "master_drug_barcodes",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "master_drugs",
                schema: "platform");
        }
    }
}
