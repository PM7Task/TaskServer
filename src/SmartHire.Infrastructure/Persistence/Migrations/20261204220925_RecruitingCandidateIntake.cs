using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RecruitingCandidateIntake : Migration
    {
        private static readonly string[] SubmissionKey = ["organization_id", "actor_id", "key"];
        private static readonly string[] LegacySubmissionKey = ["organization_id", "candidate_id", "key"];
        private static readonly string[] OrganizationKey = ["organization_id", "id"];
        private static readonly string[] CandidateEmail = ["organization_id", "intake_vacancy_id", "email"];
        private static readonly string[] CandidateVacancy = ["organization_id", "intake_vacancy_id"];
        private static readonly string[] ApplicationCandidate = ["organization_id", "candidate_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_applications_AspNetUsers_candidate_id",
                table: "applications");

            migrationBuilder.DropPrimaryKey(
                name: "PK_application_submissions",
                table: "application_submissions");

            migrationBuilder.AddColumn<Guid>(
                name: "actor_id",
                table: "application_submissions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.Sql("UPDATE application_submissions SET actor_id = candidate_id");
            migrationBuilder.Sql("ALTER TABLE application_submissions ALTER COLUMN actor_id DROP DEFAULT");

            migrationBuilder.AddPrimaryKey(
                name: "PK_application_submissions",
                table: "application_submissions",
                columns: SubmissionKey);

            migrationBuilder.CreateTable(
                name: "candidates",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    intake_vacancy_id = table.Column<Guid>(type: "uuid", nullable: true),
                    display_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_candidates", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_candidates_intake", "(user_id IS NOT NULL AND user_id = id AND intake_vacancy_id IS NULL AND email IS NULL)\nOR (user_id IS NULL AND intake_vacancy_id IS NOT NULL AND email IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_candidates_AspNetUsers_user_id",
                        column: x => x.user_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_candidates_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_candidates_vacancies_organization_id_intake_vacancy_id",
                        columns: x => new { x.organization_id, x.intake_vacancy_id },
                        principalTable: "vacancies",
                        principalColumns: OrganizationKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.Sql("""
                INSERT INTO candidates (organization_id, id, user_id, display_name, created_at)
                SELECT application.organization_id, application.candidate_id, application.candidate_id,
                       account."DisplayName", min(application.created_at)
                FROM applications AS application
                JOIN "AspNetUsers" AS account ON account."Id" = application.candidate_id
                GROUP BY application.organization_id, application.candidate_id, account."DisplayName"
                """);

            migrationBuilder.CreateIndex(
                name: "IX_application_submissions_actor_id",
                table: "application_submissions",
                column: "actor_id");

            migrationBuilder.CreateIndex(
                name: "IX_candidates_organization_id_intake_vacancy_id_email",
                table: "candidates",
                columns: CandidateEmail,
                unique: true,
                filter: "email IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_candidates_organization_id_intake_vacancy_id",
                table: "candidates",
                columns: CandidateVacancy);

            migrationBuilder.CreateIndex(
                name: "IX_candidates_user_id",
                table: "candidates",
                column: "user_id");

            migrationBuilder.AddForeignKey(
                name: "FK_application_submissions_AspNetUsers_actor_id",
                table: "application_submissions",
                column: "actor_id",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_applications_candidates_organization_id_candidate_id",
                table: "applications",
                columns: ApplicationCandidate,
                principalTable: "candidates",
                principalColumns: OrganizationKey,
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM candidates WHERE user_id IS NULL) THEN
                        RAISE EXCEPTION 'Cannot downgrade while manually created candidates exist';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_application_submissions_AspNetUsers_actor_id",
                table: "application_submissions");

            migrationBuilder.DropForeignKey(
                name: "FK_applications_candidates_organization_id_candidate_id",
                table: "applications");

            migrationBuilder.DropTable(
                name: "candidates");

            migrationBuilder.DropPrimaryKey(
                name: "PK_application_submissions",
                table: "application_submissions");

            migrationBuilder.DropIndex(
                name: "IX_application_submissions_actor_id",
                table: "application_submissions");

            migrationBuilder.DropColumn(
                name: "actor_id",
                table: "application_submissions");

            migrationBuilder.AddPrimaryKey(
                name: "PK_application_submissions",
                table: "application_submissions",
                columns: LegacySubmissionKey);

            migrationBuilder.AddForeignKey(
                name: "FK_applications_AspNetUsers_candidate_id",
                table: "applications",
                column: "candidate_id",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
