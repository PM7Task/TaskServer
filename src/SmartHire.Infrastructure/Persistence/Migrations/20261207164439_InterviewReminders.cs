using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InterviewReminders : Migration
    {
        private static readonly string[] RecipientKey = ["interview_id", "interview_schedule_version", "user_id", "membership_id"];
        private static readonly string[] NotificationInterviewKey = ["organization_id", "interview_id"];
        private static readonly string[] InterviewKey = ["organization_id", "id"];
        private static readonly string[] PollingKey = ["start_at", "id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "interview_id",
                table: "notifications",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "interview_schedule_version",
                table: "notifications",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "reminder_sent_for_schedule",
                table: "interviews",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "schedule_version",
                table: "interviews",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateIndex(
                name: "IX_notifications_interview_id_interview_schedule_version_user_~",
                table: "notifications",
                columns: RecipientKey,
                unique: true,
                filter: "interview_id IS NOT NULL")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_notifications_organization_id_interview_id",
                table: "notifications",
                columns: NotificationInterviewKey);

            migrationBuilder.AddCheckConstraint(
                name: "ck_notification_interview",
                table: "notifications",
                sql: "(type = 'InterviewReminder' AND interview_id IS NOT NULL AND interview_schedule_version > 0 AND interview_schedule_version IS NOT NULL) OR (type <> 'InterviewReminder' AND interview_id IS NULL AND interview_schedule_version IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_interviews_start_at_id",
                table: "interviews",
                columns: PollingKey,
                filter: "reminder_sent_for_schedule IS DISTINCT FROM schedule_version AND status IN ('Scheduled', 'Confirmed') AND start_at IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_interview_schedule_version",
                table: "interviews",
                sql: "schedule_version BETWEEN 1 AND version AND (reminder_sent_for_schedule IS NULL OR reminder_sent_for_schedule BETWEEN 1 AND schedule_version)");

            migrationBuilder.AddForeignKey(
                name: "FK_notifications_interviews_organization_id_interview_id",
                table: "notifications",
                columns: NotificationInterviewKey,
                principalTable: "interviews",
                principalColumns: InterviewKey,
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM notifications WHERE type = 'InterviewReminder') THEN
                        RAISE EXCEPTION 'Cannot remove interview reminders while notification history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_notifications_interviews_organization_id_interview_id",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "IX_notifications_interview_id_interview_schedule_version_user_~",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "IX_notifications_organization_id_interview_id",
                table: "notifications");

            migrationBuilder.DropCheckConstraint(
                name: "ck_notification_interview",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "IX_interviews_start_at_id",
                table: "interviews");

            migrationBuilder.DropCheckConstraint(
                name: "ck_interview_schedule_version",
                table: "interviews");

            migrationBuilder.DropColumn(
                name: "interview_id",
                table: "notifications");

            migrationBuilder.DropColumn(
                name: "interview_schedule_version",
                table: "notifications");

            migrationBuilder.DropColumn(
                name: "reminder_sent_for_schedule",
                table: "interviews");

            migrationBuilder.DropColumn(
                name: "schedule_version",
                table: "interviews");
        }
    }
}
