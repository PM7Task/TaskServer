using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationComments : Migration
    {
        private static readonly string[] OrganizationAndId = ["organization_id", "id"];
        private static readonly string[] MentionMembership = ["organization_id", "membership_id"];
        private static readonly string[] ApplicationAndDate = ["organization_id", "application_id", "created_at"];
        private static readonly string[] CommentAuthor = ["organization_id", "author_membership_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "application_comments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    author_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_application_comments", x => x.id);
                    table.UniqueConstraint("AK_application_comments_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_application_comments_body", "btrim(body) <> ''");
                    table.ForeignKey(
                        name: "FK_application_comments_applications_organization_id_applicati~",
                        columns: x => new { x.organization_id, x.application_id },
                        principalTable: "applications",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_application_comments_memberships_organization_id_author_mem~",
                        columns: x => new { x.organization_id, x.author_membership_id },
                        principalTable: "memberships",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "application_comment_mentions",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    comment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    membership_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_application_comment_mentions", x => new { x.organization_id, x.comment_id, x.membership_id });
                    table.ForeignKey(
                        name: "FK_application_comment_mentions_application_comments_organizat~",
                        columns: x => new { x.organization_id, x.comment_id },
                        principalTable: "application_comments",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_application_comment_mentions_memberships_organization_id_me~",
                        columns: x => new { x.organization_id, x.membership_id },
                        principalTable: "memberships",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_application_comment_mentions_organization_id_membership_id",
                table: "application_comment_mentions",
                columns: MentionMembership);

            migrationBuilder.CreateIndex(
                name: "IX_application_comments_organization_id_application_id_created~",
                table: "application_comments",
                columns: ApplicationAndDate);

            migrationBuilder.CreateIndex(
                name: "IX_application_comments_organization_id_author_membership_id",
                table: "application_comments",
                columns: CommentAuthor);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM application_comments)
                        OR EXISTS (SELECT 1 FROM notifications WHERE type = 'ApplicationCommentMentioned') THEN
                        RAISE EXCEPTION 'Cannot roll back while internal comment history exists';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "application_comment_mentions");

            migrationBuilder.DropTable(
                name: "application_comments");
        }
    }
}
