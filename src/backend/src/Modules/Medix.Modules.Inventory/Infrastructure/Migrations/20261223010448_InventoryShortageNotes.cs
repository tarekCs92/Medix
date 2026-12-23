using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Inventory.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InventoryShortageNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "shortage_notes",
                schema: "inventory",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    branch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    product_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    item_name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Arabic_100_CI_AI"),
                    request_count = table.Column<int>(type: "int", nullable: false),
                    customer_name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true, collation: "Arabic_100_CI_AI"),
                    customer_phone = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true, collation: "Arabic_100_CI_AI"),
                    notes = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true, collation: "Arabic_100_CI_AI"),
                    status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Arabic_100_CI_AI"),
                    last_requested_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    created_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    updated_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    is_deleted = table.Column<bool>(type: "bit", nullable: false),
                    origin_node_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    row_version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shortage_notes", x => x.id);
                    table.CheckConstraint("ck_shortage_notes_status", "status IN ('open', 'ordered', 'done')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_shortage_notes_branch_id_status_last_requested_at",
                schema: "inventory",
                table: "shortage_notes",
                columns: new[] { "branch_id", "status", "last_requested_at" });

            migrationBuilder.CreateIndex(
                name: "ix_shortage_notes_product_id",
                schema: "inventory",
                table: "shortage_notes",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "ix_shortage_notes_tenant_id",
                schema: "inventory",
                table: "shortage_notes",
                column: "tenant_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "shortage_notes",
                schema: "inventory");
        }
    }
}
