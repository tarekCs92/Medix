using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Medix.Modules.Identity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentSequences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "document_sequences",
                schema: "identity",
                columns: table => new
                {
                    branch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    doc_type = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false, collation: "Arabic_100_CI_AI"),
                    year = table.Column<int>(type: "int", nullable: false),
                    next_value = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document_sequences", x => new { x.branch_id, x.doc_type, x.year });
                    table.ForeignKey(
                        name: "fk_document_sequences_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "identity",
                        principalTable: "branches",
                        principalColumn: "id");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "document_sequences",
                schema: "identity");
        }
    }
}
