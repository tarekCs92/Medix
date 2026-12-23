using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Inventory.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ShelvesAndPriceChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_counts_scope",
                schema: "inventory",
                table: "stock_counts");

            migrationBuilder.DropIndex(
                name: "ix_batches_branch_id_product_id_batch_no_expiry_date_sell_price",
                schema: "inventory",
                table: "batches");

            migrationBuilder.AddColumn<string>(
                name: "shelf",
                schema: "inventory",
                table: "stock_counts",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true,
                collation: "Arabic_100_CI_AI");

            migrationBuilder.CreateTable(
                name: "price_changes",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    number = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false, collation: "Arabic_100_CI_AI"),
                    changed_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    reason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true, collation: "Arabic_100_CI_AI"),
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
                    table.PrimaryKey("pk_price_changes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "product_locations",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    product_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    shelf = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false, collation: "Arabic_100_CI_AI"),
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
                    table.PrimaryKey("pk_product_locations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "price_change_lines",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    price_change_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    product_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    batch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    old_price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    new_price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    price_unit_factor = table.Column<int>(type: "int", nullable: false),
                    qty_base = table.Column<int>(type: "int", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    branch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    line_no = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_change_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_price_change_lines_batches_batch_id",
                        column: x => x.batch_id,
                        principalSchema: "inventory",
                        principalTable: "batches",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_price_change_lines_price_changes_price_change_id",
                        column: x => x.price_change_id,
                        principalSchema: "inventory",
                        principalTable: "price_changes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_counts_scope",
                schema: "inventory",
                table: "stock_counts",
                sql: "scope IN ('full', 'partial', 'category', 'shelf')");

            migrationBuilder.CreateIndex(
                name: "ix_batches_branch_id_product_id_batch_no_expiry_date_sell_price",
                schema: "inventory",
                table: "batches",
                columns: new[] { "branch_id", "product_id", "batch_no", "expiry_date", "sell_price" });

            migrationBuilder.CreateIndex(
                name: "ix_price_change_lines_batch_id",
                schema: "inventory",
                table: "price_change_lines",
                column: "batch_id");

            migrationBuilder.CreateIndex(
                name: "ix_price_change_lines_price_change_id",
                schema: "inventory",
                table: "price_change_lines",
                column: "price_change_id");

            migrationBuilder.CreateIndex(
                name: "ix_price_change_lines_tenant_id",
                schema: "inventory",
                table: "price_change_lines",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_price_changes_branch_id_changed_at",
                schema: "inventory",
                table: "price_changes",
                columns: new[] { "branch_id", "changed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_price_changes_tenant_id",
                schema: "inventory",
                table: "price_changes",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_price_changes_tenant_id_number",
                schema: "inventory",
                table: "price_changes",
                columns: new[] { "tenant_id", "number" },
                unique: true,
                filter: "is_deleted = 0");

            migrationBuilder.CreateIndex(
                name: "ix_product_locations_branch_id_product_id",
                schema: "inventory",
                table: "product_locations",
                columns: new[] { "branch_id", "product_id" },
                unique: true,
                filter: "is_deleted = 0");

            migrationBuilder.CreateIndex(
                name: "ix_product_locations_branch_id_shelf",
                schema: "inventory",
                table: "product_locations",
                columns: new[] { "branch_id", "shelf" });

            migrationBuilder.CreateIndex(
                name: "ix_product_locations_tenant_id",
                schema: "inventory",
                table: "product_locations",
                column: "tenant_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "price_change_lines",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "product_locations",
                schema: "inventory");

            migrationBuilder.DropTable(
                name: "price_changes",
                schema: "inventory");

            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_counts_scope",
                schema: "inventory",
                table: "stock_counts");

            migrationBuilder.DropIndex(
                name: "ix_batches_branch_id_product_id_batch_no_expiry_date_sell_price",
                schema: "inventory",
                table: "batches");

            migrationBuilder.DropColumn(
                name: "shelf",
                schema: "inventory",
                table: "stock_counts");

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_counts_scope",
                schema: "inventory",
                table: "stock_counts",
                sql: "scope IN ('full', 'partial', 'category')");

            migrationBuilder.CreateIndex(
                name: "ix_batches_branch_id_product_id_batch_no_expiry_date_sell_price",
                schema: "inventory",
                table: "batches",
                columns: new[] { "branch_id", "product_id", "batch_no", "expiry_date", "sell_price" },
                unique: true,
                filter: "is_deleted = 0");
        }
    }
}
