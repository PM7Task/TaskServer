using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationEmailDelivery : Migration
    {
        private static readonly string[] OrganizationAndId = ["organization_id", "id"];
        private static readonly string[] RetryAndMessage = ["next_attempt_at", "message_id"];
        private static readonly string[] OrganizationAndMessage = ["organization_id", "message_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "message_email_deliveries",
                columns: table => new
                {
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_message_email_deliveries", x => x.message_id);
                    table.CheckConstraint("ck_message_email_state", "attempts BETWEEN 0 AND 5 AND ((status = 'Sent' AND sent_at IS NOT NULL) OR (status IN ('Pending', 'Failed') AND sent_at IS NULL))");
                    table.ForeignKey(
                        name: "FK_message_email_deliveries_application_messages_organization_~",
                        columns: x => new { x.organization_id, x.message_id },
                        principalTable: "application_messages",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_message_email_deliveries_next_attempt_at_message_id",
                table: "message_email_deliveries",
                columns: RetryAndMessage,
                filter: "status = 'Pending'");

            migrationBuilder.CreateIndex(
                name: "IX_message_email_deliveries_organization_id_message_id",
                table: "message_email_deliveries",
                columns: OrganizationAndMessage);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM message_email_deliveries) THEN
                        RAISE EXCEPTION 'Cannot roll back while email delivery history exists';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "message_email_deliveries");
        }
    }
}
