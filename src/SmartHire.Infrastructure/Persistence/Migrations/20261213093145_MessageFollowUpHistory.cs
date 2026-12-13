using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MessageFollowUpHistory : Migration
    {
        private static readonly string[] OrganizationAndMessage = ["organization_id", "message_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_message_follow_ups_organization_id_message_id",
                table: "message_follow_ups");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_message_follow_ups_organization_id_message_id",
                table: "message_follow_ups",
                columns: OrganizationAndMessage);

            migrationBuilder.CreateTable(
                name: "message_follow_up_events",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_message_follow_up_events", x => new { x.organization_id, x.message_id, x.version });
                    table.CheckConstraint("ck_message_follow_up_event_version", "version >= 1 AND (NOT completed OR version >= 2)");
                    table.ForeignKey(
                        name: "FK_message_follow_up_events_message_follow_ups_organization_id~",
                        columns: x => new { x.organization_id, x.message_id },
                        principalTable: "message_follow_ups",
                        principalColumns: OrganizationAndMessage,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                INSERT INTO message_follow_up_events (organization_id, message_id, version, occurred_at, completed)
                SELECT organization_id, message_id, version, updated_at, completed_at IS NOT NULL
                FROM message_follow_ups;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1 FROM message_follow_up_events event
                        JOIN message_follow_ups task USING (organization_id, message_id)
                        WHERE event.version <> task.version
                    ) THEN
                        RAISE EXCEPTION 'Cannot roll back while earlier follow-up events exist';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "message_follow_up_events");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_message_follow_ups_organization_id_message_id",
                table: "message_follow_ups");

            migrationBuilder.CreateIndex(
                name: "IX_message_follow_ups_organization_id_message_id",
                table: "message_follow_ups",
                columns: OrganizationAndMessage);
        }
    }
}
