using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MessageFollowUps : Migration
    {
        private static readonly string[] OrganizationAndId = ["organization_id", "id"];
        private static readonly string[] CreatorMembership = ["organization_id", "created_by_membership_id"];
        private static readonly string[] OrganizationAndDueDate = ["organization_id", "due_at"];
        private static readonly string[] OrganizationAndMessage = ["organization_id", "message_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_application_messages_organization_id_id",
                table: "application_messages",
                columns: OrganizationAndId);

            migrationBuilder.CreateTable(
                name: "message_follow_ups",
                columns: table => new
                {
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_by_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_message_follow_ups", x => x.message_id);
                    table.CheckConstraint("ck_message_follow_up_state", "version >= 1 AND (completed_at IS NULL OR completed_at = updated_at)");
                    table.ForeignKey(
                        name: "FK_message_follow_ups_application_messages_organization_id_mes~",
                        columns: x => new { x.organization_id, x.message_id },
                        principalTable: "application_messages",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_message_follow_ups_memberships_organization_id_created_by_m~",
                        columns: x => new { x.organization_id, x.created_by_membership_id },
                        principalTable: "memberships",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_message_follow_ups_organization_id_created_by_membership_id",
                table: "message_follow_ups",
                columns: CreatorMembership);

            migrationBuilder.CreateIndex(
                name: "IX_message_follow_ups_organization_id_due_at",
                table: "message_follow_ups",
                columns: OrganizationAndDueDate,
                filter: "completed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_message_follow_ups_organization_id_message_id",
                table: "message_follow_ups",
                columns: OrganizationAndMessage);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM message_follow_ups) THEN
                        RAISE EXCEPTION 'Cannot roll back while message follow-up history exists';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "message_follow_ups");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_application_messages_organization_id_id",
                table: "application_messages");
        }
    }
}
