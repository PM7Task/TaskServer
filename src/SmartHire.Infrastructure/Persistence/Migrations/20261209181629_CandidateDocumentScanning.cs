using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CandidateDocumentScanning : Migration
    {
        private static readonly string[] ScanAttemptedAndCreated = ["scan_attempted_at", "created_at"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_documents_scan_status",
                table: "documents");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "scan_attempted_at",
                table: "documents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "document_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    session_id = table.Column<Guid>(type: "uuid", nullable: true),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    trace_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_events", x => x.id);
                });

            migrationBuilder.Sql("""
                INSERT INTO document_events (id, document_id, actor_id, session_id, code, trace_id, occurred_at)
                SELECT id, resource_id, user_id, session_id, code, trace_id, occurred_at
                FROM security_events WHERE resource_id IS NOT NULL;
                DELETE FROM security_events WHERE resource_id IS NOT NULL;
                """);
            migrationBuilder.DropColumn(name: "resource_id", table: "security_events");

            migrationBuilder.CreateIndex(
                name: "IX_documents_scan_attempted_at_created_at",
                table: "documents",
                columns: ScanAttemptedAndCreated,
                filter: "scan_status = 'Pending'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_documents_scan_attempt",
                table: "documents",
                sql: "scan_attempted_at IS NULL OR scan_attempted_at >= created_at");

            migrationBuilder.AddCheckConstraint(
                name: "ck_documents_scan_status",
                table: "documents",
                sql: "scan_status IN ('Pending', 'Clean', 'Infected')");

            migrationBuilder.CreateIndex(
                name: "IX_document_events_document_id",
                table: "document_events",
                column: "document_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM documents WHERE scan_status <> 'Pending') THEN
                        RAISE EXCEPTION 'Cannot roll back after terminal scan results are stored';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropIndex(
                name: "IX_documents_scan_attempted_at_created_at",
                table: "documents");

            migrationBuilder.DropCheckConstraint(
                name: "ck_documents_scan_attempt",
                table: "documents");

            migrationBuilder.DropCheckConstraint(
                name: "ck_documents_scan_status",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "scan_attempted_at",
                table: "documents");

            migrationBuilder.AddColumn<Guid>(
                name: "resource_id",
                table: "security_events",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql("""
                INSERT INTO security_events (id, resource_id, user_id, session_id, code, trace_id, occurred_at, succeeded)
                SELECT id, document_id, actor_id, session_id, code, trace_id, occurred_at, true
                FROM document_events;
                """);
            migrationBuilder.DropTable(name: "document_events");

            migrationBuilder.AddCheckConstraint(
                name: "ck_documents_scan_status",
                table: "documents",
                sql: "scan_status = 'Pending'");
        }
    }
}
