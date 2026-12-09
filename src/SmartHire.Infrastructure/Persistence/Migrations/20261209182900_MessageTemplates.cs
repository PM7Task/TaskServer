using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MessageTemplates : Migration
    {
        private static readonly string[] OrganizationAndId = ["organization_id", "id"];
        private static readonly string[] OrganizationAndAuthor = ["organization_id", "author_membership_id"];
        private static readonly string[] OrganizationUpdatedAndId = ["organization_id", "updated_at", "id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "message_templates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    archived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_message_templates", x => x.id);
                    table.UniqueConstraint("AK_message_templates_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_message_template_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_message_templates_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "message_template_versions",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    subject = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    body = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    author_membership_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_message_template_versions", x => new { x.organization_id, x.template_id, x.version });
                    table.CheckConstraint("ck_message_template_content", "version >= 1 AND btrim(name) <> '' AND btrim(subject) <> '' AND btrim(body) <> ''");
                    table.ForeignKey(
                        name: "FK_message_template_versions_memberships_organization_id_autho~",
                        columns: x => new { x.organization_id, x.author_membership_id },
                        principalTable: "memberships",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_message_template_versions_message_templates_organization_id~",
                        columns: x => new { x.organization_id, x.template_id },
                        principalTable: "message_templates",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_message_template_versions_organization_id_author_membership~",
                table: "message_template_versions",
                columns: OrganizationAndAuthor);

            migrationBuilder.CreateIndex(
                name: "IX_message_templates_organization_id_updated_at_id",
                table: "message_templates",
                columns: OrganizationUpdatedAndId,
                filter: "archived_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM message_template_versions) THEN
                        RAISE EXCEPTION 'Cannot roll back while message template history exists';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "message_template_versions");

            migrationBuilder.DropTable(
                name: "message_templates");
        }
    }
}
