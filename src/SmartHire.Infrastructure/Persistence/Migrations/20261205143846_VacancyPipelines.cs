using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VacancyPipelines : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] RevisionKey = ["organization_id", "template_id", "version"];
        private static readonly string[] StageKey = ["organization_id", "template_id", "version", "stage_id"];
        private static readonly string[] AssignmentKey = ["organization_id", "template_id", "template_version"];
        private static readonly string[] EntryKey = ["organization_id", "pipeline_template_id", "pipeline_template_version", "pipeline_entry_stage_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "pipeline_entry_stage_id",
                table: "applications",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "pipeline_template_id",
                table: "applications",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "pipeline_template_version",
                table: "applications",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "vacancy_pipelines",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vacancy_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_version = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vacancy_pipelines", x => new { x.organization_id, x.vacancy_id });
                    table.CheckConstraint("ck_vacancy_pipeline_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_vacancy_pipelines_pipeline_template_versions_organization_i~",
                        columns: x => new { x.organization_id, x.template_id, x.template_version },
                        principalTable: "pipeline_template_versions",
                        principalColumns: RevisionKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_vacancy_pipelines_vacancies_organization_id_vacancy_id",
                        columns: x => new { x.organization_id, x.vacancy_id },
                        principalTable: "vacancies",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_applications_organization_id_pipeline_template_id_pipeline_~",
                table: "applications",
                columns: EntryKey);

            migrationBuilder.AddCheckConstraint(
                name: "ck_applications_pipeline_entry",
                table: "applications",
                sql: "num_nonnulls(pipeline_template_id, pipeline_template_version, pipeline_entry_stage_id) IN (0, 3)");

            migrationBuilder.CreateIndex(
                name: "IX_vacancy_pipelines_organization_id_template_id_template_vers~",
                table: "vacancy_pipelines",
                columns: AssignmentKey);

            migrationBuilder.AddForeignKey(
                name: "FK_applications_pipeline_template_stages_organization_id_pipel~",
                table: "applications",
                columns: EntryKey,
                principalTable: "pipeline_template_stages",
                principalColumns: StageKey,
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM vacancy_pipelines) OR EXISTS (SELECT 1 FROM applications WHERE pipeline_template_id IS NOT NULL) THEN
                        RAISE EXCEPTION 'Cannot remove vacancy pipelines while assignments or application entries exist.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_applications_pipeline_template_stages_organization_id_pipel~",
                table: "applications");

            migrationBuilder.DropTable(
                name: "vacancy_pipelines");

            migrationBuilder.DropIndex(
                name: "IX_applications_organization_id_pipeline_template_id_pipeline_~",
                table: "applications");

            migrationBuilder.DropCheckConstraint(
                name: "ck_applications_pipeline_entry",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "pipeline_entry_stage_id",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "pipeline_template_id",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "pipeline_template_version",
                table: "applications");
        }
    }
}
