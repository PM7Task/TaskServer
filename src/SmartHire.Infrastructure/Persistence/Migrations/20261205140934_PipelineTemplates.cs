using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PipelineTemplates : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] RevisionKey = ["organization_id", "template_id", "version"];
        private static readonly string[] StageKey = ["organization_id", "template_id", "version", "stage_id"];
        private static readonly string[] PositionKey = ["organization_id", "template_id", "version", "position"];
        private static readonly string[] DestinationKey = ["organization_id", "template_id", "version", "to_stage_id"];
        private static readonly string[] AuthorKey = ["organization_id", "author_membership_id"];
        private static readonly string[] ListKey = ["organization_id", "updated_at", "id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "pipeline_templates",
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
                    table.PrimaryKey("PK_pipeline_templates", x => x.id);
                    table.UniqueConstraint("AK_pipeline_templates_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_pipeline_template_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_pipeline_templates_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pipeline_template_versions",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    author_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pipeline_template_versions", x => new { x.organization_id, x.template_id, x.version });
                    table.ForeignKey(
                        name: "FK_pipeline_template_versions_memberships_organization_id_auth~",
                        columns: x => new { x.organization_id, x.author_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pipeline_template_versions_pipeline_templates_organization_~",
                        columns: x => new { x.organization_id, x.template_id },
                        principalTable: "pipeline_templates",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pipeline_template_stages",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    stage_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    canonical_stage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    sla_hours = table.Column<int>(type: "integer", nullable: true),
                    assignee_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pipeline_template_stages", x => new { x.organization_id, x.template_id, x.version, x.stage_id });
                    table.CheckConstraint("ck_pipeline_template_stage_position", "position >= 0");
                    table.CheckConstraint("ck_pipeline_template_stage_sla", "sla_hours BETWEEN 1 AND 8760");
                    table.ForeignKey(
                        name: "FK_pipeline_template_stages_pipeline_template_versions_organiz~",
                        columns: x => new { x.organization_id, x.template_id, x.version },
                        principalTable: "pipeline_template_versions",
                        principalColumns: RevisionKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pipeline_template_transitions",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    from_stage_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_stage_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pipeline_template_transitions", x => new { x.organization_id, x.template_id, x.version, x.from_stage_id, x.to_stage_id });
                    table.CheckConstraint("ck_pipeline_template_transition", "from_stage_id <> to_stage_id");
                    table.ForeignKey(
                        name: "FK_pipeline_template_transitions_pipeline_template_stages_orga~",
                        columns: x => new { x.organization_id, x.template_id, x.version, x.from_stage_id },
                        principalTable: "pipeline_template_stages",
                        principalColumns: StageKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_pipeline_template_transitions_pipeline_template_stages_org~1",
                        columns: x => new { x.organization_id, x.template_id, x.version, x.to_stage_id },
                        principalTable: "pipeline_template_stages",
                        principalColumns: StageKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_pipeline_template_stages_organization_id_template_id_versio~",
                table: "pipeline_template_stages",
                columns: PositionKey,
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pipeline_template_transitions_organization_id_template_id_v~",
                table: "pipeline_template_transitions",
                columns: DestinationKey);

            migrationBuilder.CreateIndex(
                name: "IX_pipeline_template_versions_organization_id_author_membershi~",
                table: "pipeline_template_versions",
                columns: AuthorKey);

            migrationBuilder.CreateIndex(
                name: "IX_pipeline_templates_organization_id_updated_at_id",
                table: "pipeline_templates",
                columns: ListKey,
                filter: "archived_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pipeline_templates) THEN
                        RAISE EXCEPTION 'Cannot remove pipeline templates while template history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "pipeline_template_transitions");

            migrationBuilder.DropTable(
                name: "pipeline_template_stages");

            migrationBuilder.DropTable(
                name: "pipeline_template_versions");

            migrationBuilder.DropTable(
                name: "pipeline_templates");
        }
    }
}
