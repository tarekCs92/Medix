using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEdgeNodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "nodes",
                schema: "identity",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    branch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Arabic_100_CI_AI"),
                    activation_code_hash = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Arabic_100_CI_AI"),
                    activation_expires_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    secret_hash = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true, collation: "Arabic_100_CI_AI"),
                    status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Arabic_100_CI_AI"),
                    app_version = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true, collation: "Arabic_100_CI_AI"),
                    clock_offset_ms = table.Column<int>(type: "int", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    last_push_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    last_pull_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    pending_outbox_count = table.Column<int>(type: "int", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    created_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_nodes", x => x.id);
                    table.CheckConstraint("ck_nodes_status", "status IN ('pending', 'active', 'revoked')");
                    table.ForeignKey(
                        name: "fk_nodes_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "identity",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_nodes_activation_code_hash",
                schema: "identity",
                table: "nodes",
                column: "activation_code_hash",
                unique: true,
                filter: "activation_code_hash IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_nodes_branch_id",
                schema: "identity",
                table: "nodes",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "ix_nodes_tenant_id_branch_id_status",
                schema: "identity",
                table: "nodes",
                columns: new[] { "tenant_id", "branch_id", "status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "nodes",
                schema: "identity");
        }
    }
}
