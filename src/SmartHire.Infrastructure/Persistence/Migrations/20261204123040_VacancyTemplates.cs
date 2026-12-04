using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VacancyTemplates : Migration
    {
        private static readonly string[] OrganizationKey = ["organization_id", "id"];
        private static readonly string[] VacancyReference = ["organization_id", "template_id", "template_version"];
        private static readonly string[] AuthorKey = ["organization_id", "author_membership_id"];
        private static readonly string[] TemplateOrder = ["organization_id", "updated_at", "id"];
        private static readonly string[] RevisionKey = ["organization_id", "template_id", "version"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "template_id",
                table: "vacancies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "template_version",
                table: "vacancies",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "vacancy_templates",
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
                    table.PrimaryKey("PK_vacancy_templates", x => x.id);
                    table.UniqueConstraint("AK_vacancy_templates_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_vacancy_templates_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_vacancy_templates_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vacancy_template_versions",
                columns: table => new
                {
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    location = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    employment_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    requirements = table.Column<string[]>(type: "text[]", nullable: false),
                    responsibilities = table.Column<string[]>(type: "text[]", nullable: false),
                    criteria = table.Column<string[]>(type: "text[]", nullable: false),
                    salary_min_minor = table.Column<long>(type: "bigint", nullable: true),
                    salary_max_minor = table.Column<long>(type: "bigint", nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    author_membership_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vacancy_template_versions", x => new { x.organization_id, x.template_id, x.version });
                    table.CheckConstraint("ck_vacancy_template_versions_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_vacancy_template_versions_memberships_organization_id_autho~",
                        columns: x => new { x.organization_id, x.author_membership_id },
                        principalTable: "memberships",
                        principalColumns: OrganizationKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_vacancy_template_versions_vacancy_templates_organization_id~",
                        columns: x => new { x.organization_id, x.template_id },
                        principalTable: "vacancy_templates",
                        principalColumns: OrganizationKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_vacancies_organization_id_template_id_template_version",
                table: "vacancies",
                columns: VacancyReference);

            migrationBuilder.AddCheckConstraint(
                name: "ck_vacancies_template",
                table: "vacancies",
                sql: "(template_id IS NULL) = (template_version IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_vacancy_template_versions_organization_id_author_membership~",
                table: "vacancy_template_versions",
                columns: AuthorKey);

            migrationBuilder.CreateIndex(
                name: "IX_vacancy_templates_organization_id_updated_at_id",
                table: "vacancy_templates",
                columns: TemplateOrder,
                filter: "archived_at IS NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_vacancies_vacancy_template_versions_organization_id_templat~",
                table: "vacancies",
                columns: VacancyReference,
                principalTable: "vacancy_template_versions",
                principalColumns: RevisionKey,
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_vacancies_vacancy_template_versions_organization_id_templat~",
                table: "vacancies");

            migrationBuilder.DropTable(
                name: "vacancy_template_versions");

            migrationBuilder.DropTable(
                name: "vacancy_templates");

            migrationBuilder.DropIndex(
                name: "IX_vacancies_organization_id_template_id_template_version",
                table: "vacancies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_vacancies_template",
                table: "vacancies");

            migrationBuilder.DropColumn(
                name: "template_id",
                table: "vacancies");

            migrationBuilder.DropColumn(
                name: "template_version",
                table: "vacancies");
        }
    }
}
