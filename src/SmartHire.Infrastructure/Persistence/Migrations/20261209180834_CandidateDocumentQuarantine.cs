using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CandidateDocumentQuarantine : Migration
    {
        private static readonly string[] OwnerPurposeCreated = ["owner_id", "purpose", "created_at"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "resource_id",
                table: "security_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "documents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    storage_key = table.Column<Guid>(type: "uuid", nullable: false),
                    file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    media_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    purpose = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    scan_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_documents", x => x.id);
                    table.CheckConstraint("ck_documents_purpose", "purpose = 'Resume'");
                    table.CheckConstraint("ck_documents_scan_status", "scan_status = 'Pending'");
                    table.CheckConstraint("ck_documents_size", "size BETWEEN 1 AND 10485760");
                    table.ForeignKey(
                        name: "FK_documents_AspNetUsers_owner_id",
                        column: x => x.owner_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_documents_owner_id_purpose_created_at",
                table: "documents",
                columns: OwnerPurposeCreated);

            migrationBuilder.CreateIndex(
                name: "IX_documents_storage_key",
                table: "documents",
                column: "storage_key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM documents) THEN
                        RAISE EXCEPTION 'Cannot roll back while document metadata references private objects';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "documents");

            migrationBuilder.DropColumn(
                name: "resource_id",
                table: "security_events");
        }
    }
}
