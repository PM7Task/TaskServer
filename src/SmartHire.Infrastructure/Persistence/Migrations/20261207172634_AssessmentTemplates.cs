using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssessmentTemplates : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] AuthorKey = ["organization_id", "author_membership_id"];
        private static readonly string[] ActiveTemplateKey = ["organization_id", "updated_at", "id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "assessment_templates",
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
                    table.PrimaryKey("PK_assessment_templates", x => x.id);
                    table.UniqueConstraint("AK_assessment_templates_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_assessment_template_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_assessment_templates_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "assessment_template_versions",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    content = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    author_membership_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assessment_template_versions", x => new { x.organization_id, x.template_id, x.version });
                    table.CheckConstraint("ck_assessment_template_revision", "version >= 1 AND btrim(name) <> '' AND type IN ('Questionnaire', 'Test', 'Case', 'PracticalTask')");
                    table.ForeignKey(
                        name: "FK_assessment_template_versions_assessment_templates_organizat~",
                        columns: x => new { x.organization_id, x.template_id },
                        principalTable: "assessment_templates",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_assessment_template_versions_memberships_organization_id_au~",
                        columns: x => new { x.organization_id, x.author_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_assessment_template_versions_organization_id_author_members~",
                table: "assessment_template_versions",
                columns: AuthorKey);

            migrationBuilder.CreateIndex(
                name: "IX_assessment_templates_organization_id_updated_at_id",
                table: "assessment_templates",
                columns: ActiveTemplateKey,
                filter: "archived_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM assessment_template_versions) THEN
                        RAISE EXCEPTION 'Cannot remove assessment templates while template revisions exist.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "assessment_template_versions");

            migrationBuilder.DropTable(
                name: "assessment_templates");
        }
    }
}
