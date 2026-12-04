using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PublicVacancies : Migration
    {
        private static readonly string[] TenantStateColumns = ["organization_id", "status", "updated_at"];
        private static readonly string[] PublicSortColumns = ["status", "updated_at", "id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "vacancies",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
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
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vacancies", x => x.id);
                    table.CheckConstraint("ck_vacancies_approval", "published_at IS NULL OR (approved_at IS NOT NULL AND published_at >= approved_at)");
                    table.CheckConstraint("ck_vacancies_publication", "status <> 'Published' OR published_at IS NOT NULL");
                    table.CheckConstraint("ck_vacancies_salary", "(salary_min_minor IS NULL OR salary_min_minor >= 0)\nAND (salary_max_minor IS NULL OR salary_max_minor >= 0)\nAND (salary_min_minor IS NULL OR salary_max_minor IS NULL OR salary_min_minor <= salary_max_minor)\nAND ((salary_min_minor IS NULL AND salary_max_minor IS NULL) = (currency IS NULL))\nAND (currency IS NULL OR currency ~ '^[A-Z]{3}$')");
                    table.CheckConstraint("ck_vacancies_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_vacancies_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_vacancies_organization_id_status_updated_at",
                table: "vacancies",
                columns: TenantStateColumns);

            migrationBuilder.CreateIndex(
                name: "IX_vacancies_status_updated_at_id",
                table: "vacancies",
                columns: PublicSortColumns);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "vacancies");
        }
    }
}
