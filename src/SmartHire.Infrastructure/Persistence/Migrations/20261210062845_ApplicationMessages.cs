using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationMessages : Migration
    {
        private static readonly string[] ParentMessage = ["organization_id", "application_id", "candidate_user_id", "id"];
        private static readonly string[] OrganizationAndId = ["organization_id", "id"];
        private static readonly string[] TemplateRevision = ["organization_id", "template_id", "version"];
        private static readonly string[] CandidateAndDate = ["candidate_user_id", "created_at"];
        private static readonly string[] Reply = ["organization_id", "application_id", "candidate_user_id", "reply_to_id"];
        private static readonly string[] ApplicationAndDate = ["organization_id", "application_id", "created_at"];
        private static readonly string[] SenderMembership = ["organization_id", "sender_membership_id"];
        private static readonly string[] Template = ["organization_id", "template_id", "template_version"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "application_messages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    candidate_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sender_membership_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reply_to_id = table.Column<Guid>(type: "uuid", nullable: true),
                    template_id = table.Column<Guid>(type: "uuid", nullable: true),
                    template_version = table.Column<int>(type: "integer", nullable: true),
                    direction = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    subject = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    body = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_application_messages", x => x.id);
                    table.UniqueConstraint("AK_application_messages_organization_id_application_id_candida~", x => new { x.organization_id, x.application_id, x.candidate_user_id, x.id });
                    table.CheckConstraint("ck_application_messages_direction", "(direction = 'ToCandidate' AND sender_membership_id IS NOT NULL) OR (direction = 'ToRecruiter' AND sender_membership_id IS NULL)");
                    table.CheckConstraint("ck_application_messages_reply", "direction <> 'ToRecruiter' OR reply_to_id IS NOT NULL");
                    table.CheckConstraint("ck_application_messages_template", "num_nonnulls(template_id, template_version) IN (0, 2) AND (template_id IS NULL OR (reply_to_id IS NULL AND direction = 'ToCandidate'))");
                    table.CheckConstraint("ck_application_messages_text", "btrim(subject) <> '' AND btrim(body) <> ''");
                    table.ForeignKey(
                        name: "FK_application_messages_AspNetUsers_candidate_user_id",
                        column: x => x.candidate_user_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_application_messages_application_messages_organization_id_a~",
                        columns: x => new { x.organization_id, x.application_id, x.candidate_user_id, x.reply_to_id },
                        principalTable: "application_messages",
                        principalColumns: ParentMessage,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_application_messages_applications_organization_id_applicati~",
                        columns: x => new { x.organization_id, x.application_id },
                        principalTable: "applications",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_application_messages_memberships_organization_id_sender_mem~",
                        columns: x => new { x.organization_id, x.sender_membership_id },
                        principalTable: "memberships",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_application_messages_message_template_versions_organization~",
                        columns: x => new { x.organization_id, x.template_id, x.template_version },
                        principalTable: "message_template_versions",
                        principalColumns: TemplateRevision,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_application_messages_candidate_user_id_created_at",
                table: "application_messages",
                columns: CandidateAndDate);

            migrationBuilder.CreateIndex(
                name: "IX_application_messages_organization_id_application_id_candida~",
                table: "application_messages",
                columns: Reply);

            migrationBuilder.CreateIndex(
                name: "IX_application_messages_organization_id_application_id_created~",
                table: "application_messages",
                columns: ApplicationAndDate);

            migrationBuilder.CreateIndex(
                name: "IX_application_messages_organization_id_sender_membership_id",
                table: "application_messages",
                columns: SenderMembership);

            migrationBuilder.CreateIndex(
                name: "IX_application_messages_organization_id_template_id_template_v~",
                table: "application_messages",
                columns: Template);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM application_messages) THEN
                        RAISE EXCEPTION 'Cannot roll back while application message history exists';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "application_messages");
        }
    }
}
