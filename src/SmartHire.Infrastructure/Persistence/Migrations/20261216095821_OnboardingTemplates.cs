using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OnboardingTemplates : Migration
    {
        private static readonly string[] OrganizationAndId = ["organization_id", "id"];
        private static readonly string[] RevisionKey = ["organization_id", "template_id", "version"];
        private static readonly string[] ApplicationAuthor = ["organization_id", "applied_by_membership_id"];
        private static readonly string[] ApplicationRevision = ["organization_id", "template_id", "template_version"];
        private static readonly string[] RevisionAuthor = ["organization_id", "author_membership_id"];
        private static readonly string[] OrganizationDateAndId = ["organization_id", "updated_at", "id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "onboarding_templates",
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
                    table.PrimaryKey("PK_onboarding_templates", x => x.id);
                    table.UniqueConstraint("AK_onboarding_templates_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_onboarding_templates_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_onboarding_templates_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "onboarding_template_revisions",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    tasks = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    author_membership_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_onboarding_template_revisions", x => new { x.organization_id, x.template_id, x.version });
                    table.CheckConstraint("ck_onboarding_template_revisions_content", "version >= 1 AND btrim(name) <> '' AND jsonb_typeof(tasks) = 'array' AND jsonb_array_length(tasks) BETWEEN 1 AND 50");
                    table.ForeignKey(
                        name: "FK_onboarding_template_revisions_memberships_organization_id_a~",
                        columns: x => new { x.organization_id, x.author_membership_id },
                        principalTable: "memberships",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_onboarding_template_revisions_onboarding_templates_organiza~",
                        columns: x => new { x.organization_id, x.template_id },
                        principalTable: "onboarding_templates",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "onboarding_template_applications",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    onboarding_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_version = table.Column<int>(type: "integer", nullable: false),
                    applied_by_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_onboarding_template_applications", x => new { x.organization_id, x.onboarding_id, x.template_id, x.template_version });
                    table.ForeignKey(
                        name: "FK_onboarding_template_applications_memberships_organization_i~",
                        columns: x => new { x.organization_id, x.applied_by_membership_id },
                        principalTable: "memberships",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_onboarding_template_applications_onboarding_template_revisi~",
                        columns: x => new { x.organization_id, x.template_id, x.template_version },
                        principalTable: "onboarding_template_revisions",
                        principalColumns: RevisionKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_onboarding_template_applications_onboardings_organization_i~",
                        columns: x => new { x.organization_id, x.onboarding_id },
                        principalTable: "onboardings",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_onboarding_template_applications_organization_id_applied_by~",
                table: "onboarding_template_applications",
                columns: ApplicationAuthor);

            migrationBuilder.CreateIndex(
                name: "IX_onboarding_template_applications_organization_id_template_i~",
                table: "onboarding_template_applications",
                columns: ApplicationRevision);

            migrationBuilder.CreateIndex(
                name: "IX_onboarding_template_revisions_organization_id_author_member~",
                table: "onboarding_template_revisions",
                columns: RevisionAuthor);

            migrationBuilder.CreateIndex(
                name: "IX_onboarding_templates_organization_id_updated_at_id",
                table: "onboarding_templates",
                columns: OrganizationDateAndId,
                filter: "archived_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM onboarding_template_revisions) THEN
                        RAISE EXCEPTION 'Cannot roll back while onboarding template revisions exist';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "onboarding_template_applications");

            migrationBuilder.DropTable(
                name: "onboarding_template_revisions");

            migrationBuilder.DropTable(
                name: "onboarding_templates");
        }
    }
}
