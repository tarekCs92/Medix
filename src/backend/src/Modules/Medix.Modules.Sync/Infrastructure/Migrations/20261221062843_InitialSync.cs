using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Sync.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "sync");

            migrationBuilder.CreateTable(
                name: "conflicts",
                schema: "sync",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    entity = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Arabic_100_CI_AI"),
                    entity_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    winner_payload = table.Column<string>(type: "nvarchar(max)", maxLength: 200, nullable: false, collation: "Arabic_100_CI_AI"),
                    loser_payload = table.Column<string>(type: "nvarchar(max)", maxLength: 200, nullable: false, collation: "Arabic_100_CI_AI"),
                    winner_node_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    loser_node_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    detected_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    reviewed_by = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conflicts", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "edge_config",
                schema: "sync",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false),
                    node_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    tenant_slug = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true, collation: "Arabic_100_CI_AI"),
                    tenant_name_ar = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Arabic_100_CI_AI"),
                    branch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    branch_code = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true, collation: "Arabic_100_CI_AI"),
                    branch_name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Arabic_100_CI_AI"),
                    cloud_url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true, collation: "Arabic_100_CI_AI"),
                    node_secret = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true, collation: "Arabic_100_CI_AI"),
                    licence_public_key_pem = table.Column<string>(type: "nvarchar(max)", maxLength: 200, nullable: true, collation: "Arabic_100_CI_AI"),
                    licence_token = table.Column<string>(type: "nvarchar(max)", maxLength: 200, nullable: true, collation: "Arabic_100_CI_AI"),
                    licence_valid_until = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    clock_offset_ms = table.Column<long>(type: "bigint", nullable: false),
                    is_online = table.Column<bool>(type: "bit", nullable: false),
                    min_supported_version = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true, collation: "Arabic_100_CI_AI"),
                    update_required = table.Column<bool>(type: "bit", nullable: false),
                    last_heartbeat_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    last_push_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    last_pull_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    last_error = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true, collation: "Arabic_100_CI_AI"),
                    last_seen_utc = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true),
                    server_signing_private_key_pem = table.Column<string>(type: "nvarchar(max)", maxLength: 200, nullable: true, collation: "Arabic_100_CI_AI")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_edge_config", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "inbox",
                schema: "sync",
                columns: table => new
                {
                    message_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    node_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    type = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Arabic_100_CI_AI"),
                    received_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    result = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Arabic_100_CI_AI"),
                    error = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true, collation: "Arabic_100_CI_AI")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inbox", x => x.message_id);
                    table.CheckConstraint("ck_inbox_result", "result IN ('applied', 'duplicate', 'rejected')");
                });

            migrationBuilder.CreateTable(
                name: "outbox",
                schema: "sync",
                columns: table => new
                {
                    seq = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    message_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    type = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false, collation: "Arabic_100_CI_AI"),
                    aggregate_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    schema_version = table.Column<int>(type: "int", nullable: false),
                    payload = table.Column<string>(type: "nvarchar(max)", maxLength: 200, nullable: false, collation: "Arabic_100_CI_AI"),
                    created_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: false),
                    status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false, collation: "Arabic_100_CI_AI"),
                    attempts = table.Column<int>(type: "int", nullable: false),
                    last_error = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true, collation: "Arabic_100_CI_AI"),
                    sent_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox", x => x.seq);
                    table.CheckConstraint("ck_outbox_status", "status IN ('pending', 'sent', 'rejected')");
                });

            migrationBuilder.CreateTable(
                name: "state",
                schema: "sync",
                columns: table => new
                {
                    stream = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Arabic_100_CI_AI"),
                    cursor = table.Column<long>(type: "bigint", nullable: false),
                    last_pull_at = table.Column<DateTimeOffset>(type: "datetimeoffset(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_state", x => x.stream);
                });

            migrationBuilder.CreateIndex(
                name: "ix_conflicts_tenant_id_reviewed_at_detected_at",
                schema: "sync",
                table: "conflicts",
                columns: new[] { "tenant_id", "reviewed_at", "detected_at" });

            migrationBuilder.CreateIndex(
                name: "ix_inbox_tenant_id_received_at",
                schema: "sync",
                table: "inbox",
                columns: new[] { "tenant_id", "received_at" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_message_id",
                schema: "sync",
                table: "outbox",
                column: "message_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_status_aggregate_id",
                schema: "sync",
                table: "outbox",
                columns: new[] { "status", "aggregate_id" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_status_seq",
                schema: "sync",
                table: "outbox",
                columns: new[] { "status", "seq" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "conflicts",
                schema: "sync");

            migrationBuilder.DropTable(
                name: "edge_config",
                schema: "sync");

            migrationBuilder.DropTable(
                name: "inbox",
                schema: "sync");

            migrationBuilder.DropTable(
                name: "outbox",
                schema: "sync");

            migrationBuilder.DropTable(
                name: "state",
                schema: "sync");
        }
    }
}
