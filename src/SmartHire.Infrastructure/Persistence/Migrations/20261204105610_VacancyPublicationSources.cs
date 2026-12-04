using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VacancyPublicationSources : Migration
    {
        private static readonly string[] OrganizationKey = ["organization_id", "id"];
        private static readonly string[] SourceCode = ["organization_id", "code"];
        private static readonly string[] SourceKey = ["organization_id", "source_id"];
        private static readonly string[] ActorKey = ["organization_id", "updated_by_membership_id"];
        private static readonly string[] PublicationOrder = ["organization_id", "vacancy_id", "published_at", "id"];
        private static readonly string[] VacancySourceKey = ["organization_id", "vacancy_id", "source_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_vacancies_organization_id_id",
                table: "vacancies",
                columns: OrganizationKey);

            migrationBuilder.CreateTable(
                name: "sources",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sources", x => x.id);
                    table.UniqueConstraint("AK_sources_organization_id_id", x => new { x.organization_id, x.id });
                    table.ForeignKey(
                        name: "FK_sources_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vacancy_publications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vacancy_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    cost_minor = table.Column<long>(type: "bigint", nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    updated_by_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vacancy_publications", x => x.id);
                    table.CheckConstraint("ck_vacancy_publications_cost", "(cost_minor IS NULL AND currency IS NULL) OR (cost_minor IS NOT NULL AND cost_minor >= 0 AND currency IS NOT NULL AND currency ~ '^[A-Z]{3}$')");
                    table.CheckConstraint("ck_vacancy_publications_dates", "updated_at >= published_at AND (ended_at IS NULL OR ended_at = updated_at)");
                    table.CheckConstraint("ck_vacancy_publications_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_vacancy_publications_memberships_organization_id_updated_by~",
                        columns: x => new { x.organization_id, x.updated_by_membership_id },
                        principalTable: "memberships",
                        principalColumns: OrganizationKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_vacancy_publications_sources_organization_id_source_id",
                        columns: x => new { x.organization_id, x.source_id },
                        principalTable: "sources",
                        principalColumns: OrganizationKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_vacancy_publications_vacancies_organization_id_vacancy_id",
                        columns: x => new { x.organization_id, x.vacancy_id },
                        principalTable: "vacancies",
                        principalColumns: OrganizationKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_sources_organization_id_code",
                table: "sources",
                columns: SourceCode,
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_vacancy_publications_organization_id_source_id",
                table: "vacancy_publications",
                columns: SourceKey);

            migrationBuilder.CreateIndex(
                name: "IX_vacancy_publications_organization_id_updated_by_membership_~",
                table: "vacancy_publications",
                columns: ActorKey);

            migrationBuilder.CreateIndex(
                name: "IX_vacancy_publications_organization_id_vacancy_id_published_a~",
                table: "vacancy_publications",
                columns: PublicationOrder);

            migrationBuilder.CreateIndex(
                name: "IX_vacancy_publications_organization_id_vacancy_id_source_id",
                table: "vacancy_publications",
                columns: VacancySourceKey,
                unique: true,
                filter: "ended_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "vacancy_publications");

            migrationBuilder.DropTable(
                name: "sources");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_vacancies_organization_id_id",
                table: "vacancies");
        }
    }
}
