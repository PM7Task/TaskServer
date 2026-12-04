using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CandidateApplications : Migration
    {
        private static readonly string[] OrganizationKey = ["organization_id", "id"];
        private static readonly string[] PublicationKey = ["organization_id", "vacancy_id", "id"];
        private static readonly string[] CandidateApplicationKey = ["organization_id", "candidate_id", "id"];
        private static readonly string[] SubmissionReference = ["organization_id", "candidate_id", "application_id"];
        private static readonly string[] SubmissionExpiry = ["organization_id", "expires_at"];
        private static readonly string[] CandidateUpdated = ["candidate_id", "updated_at", "id"];
        private static readonly string[] CandidateVacancy = ["candidate_id", "vacancy_id"];
        private static readonly string[] OrganizationStage = ["organization_id", "canonical_stage", "updated_at"];
        private static readonly string[] PublicationReference = ["organization_id", "vacancy_id", "publication_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_vacancy_publications_organization_id_vacancy_id_id",
                table: "vacancy_publications",
                columns: PublicationKey);

            migrationBuilder.CreateTable(
                name: "applications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    vacancy_id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    candidate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vacancy_title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    publication_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stage_id = table.Column<Guid>(type: "uuid", nullable: false),
                    canonical_stage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status_reason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_applications", x => x.id);
                    table.UniqueConstraint("AK_applications_organization_id_candidate_id_id", x => new { x.organization_id, x.candidate_id, x.id });
                    table.CheckConstraint("ck_applications_dates", "updated_at >= created_at");
                    table.CheckConstraint("ck_applications_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_applications_AspNetUsers_candidate_id",
                        column: x => x.candidate_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_applications_vacancies_organization_id_vacancy_id",
                        columns: x => new { x.organization_id, x.vacancy_id },
                        principalTable: "vacancies",
                        principalColumns: OrganizationKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_applications_vacancy_publications_organization_id_vacancy_i~",
                        columns: x => new { x.organization_id, x.vacancy_id, x.publication_id },
                        principalTable: "vacancy_publications",
                        principalColumns: PublicationKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "application_submissions",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    candidate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_application_submissions", x => new { x.organization_id, x.candidate_id, x.key });
                    table.ForeignKey(
                        name: "FK_application_submissions_applications_organization_id_candid~",
                        columns: x => new { x.organization_id, x.candidate_id, x.application_id },
                        principalTable: "applications",
                        principalColumns: CandidateApplicationKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stage_history",
                columns: table => new
                {
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    stage_id = table.Column<Guid>(type: "uuid", nullable: false),
                    canonical_stage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status_reason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stage_history", x => new { x.application_id, x.version });
                    table.ForeignKey(
                        name: "FK_stage_history_applications_application_id",
                        column: x => x.application_id,
                        principalTable: "applications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_application_submissions_organization_id_candidate_id_applic~",
                table: "application_submissions",
                columns: SubmissionReference);

            migrationBuilder.CreateIndex(
                name: "IX_application_submissions_organization_id_expires_at",
                table: "application_submissions",
                columns: SubmissionExpiry);

            migrationBuilder.CreateIndex(
                name: "IX_applications_candidate_id_updated_at_id",
                table: "applications",
                columns: CandidateUpdated);

            migrationBuilder.CreateIndex(
                name: "IX_applications_candidate_id_vacancy_id",
                table: "applications",
                columns: CandidateVacancy,
                unique: true,
                filter: "canonical_stage NOT IN ('Hired', 'Rejected', 'Withdrawn')");

            migrationBuilder.CreateIndex(
                name: "IX_applications_organization_id_canonical_stage_updated_at",
                table: "applications",
                columns: OrganizationStage);

            migrationBuilder.CreateIndex(
                name: "IX_applications_organization_id_vacancy_id_publication_id",
                table: "applications",
                columns: PublicationReference);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "application_submissions");

            migrationBuilder.DropTable(
                name: "stage_history");

            migrationBuilder.DropTable(
                name: "applications");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_vacancy_publications_organization_id_vacancy_id_id",
                table: "vacancy_publications");
        }
    }
}
