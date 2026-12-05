using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CandidateMerge : Migration
    {
        private static readonly string[] OrganizationKey = ["organization_id", "id"];
        private static readonly string[] CanonicalCandidate = ["organization_id", "merged_into_candidate_id"];
        private static readonly string[] ApplicationCandidate = ["organization_id", "candidate_id"];
        private static readonly string[] ApplicationReference = ["organization_id", "application_id"];
        private static readonly string[] ActorMembership = ["organization_id", "actor_membership_id"];
        private static readonly string[] SourceCandidate = ["organization_id", "source_id"];
        private static readonly string[] TargetCandidate = ["organization_id", "target_id"];
        private static readonly string[] LegacyApplicationKey = ["organization_id", "candidate_id", "id"];
        private static readonly string[] LegacyApplicationReference = ["organization_id", "candidate_id", "application_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_application_submissions_applications_organization_id_candid~",
                table: "application_submissions");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_applications_organization_id_candidate_id_id",
                table: "applications");

            migrationBuilder.DropIndex(
                name: "IX_application_submissions_organization_id_candidate_id_applic~",
                table: "application_submissions");

            migrationBuilder.AddColumn<Guid>(
                name: "merged_into_candidate_id",
                table: "candidates",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "version",
                table: "candidates",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("ALTER TABLE candidates ALTER COLUMN version DROP DEFAULT");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_applications_organization_id_id",
                table: "applications",
                columns: OrganizationKey);

            migrationBuilder.CreateTable(
                name: "candidate_merge_history",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    applications_moved = table.Column<int>(type: "integer", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_candidate_merge_history", x => x.id);
                    table.CheckConstraint("ck_candidate_merge_pair", "source_id <> target_id");
                    table.ForeignKey(
                        name: "FK_candidate_merge_history_candidates_organization_id_source_id",
                        columns: x => new { x.organization_id, x.source_id },
                        principalTable: "candidates",
                        principalColumns: OrganizationKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_candidate_merge_history_candidates_organization_id_target_id",
                        columns: x => new { x.organization_id, x.target_id },
                        principalTable: "candidates",
                        principalColumns: OrganizationKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_candidate_merge_history_memberships_organization_id_actor_m~",
                        columns: x => new { x.organization_id, x.actor_membership_id },
                        principalTable: "memberships",
                        principalColumns: OrganizationKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_candidates_organization_id_merged_into_candidate_id",
                table: "candidates",
                columns: CanonicalCandidate);

            migrationBuilder.AddCheckConstraint(
                name: "ck_candidates_merge",
                table: "candidates",
                sql: "merged_into_candidate_id IS NULL OR (user_id IS NULL AND merged_into_candidate_id <> id)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_candidates_version",
                table: "candidates",
                sql: "version >= 1");

            migrationBuilder.CreateIndex(
                name: "IX_applications_organization_id_candidate_id",
                table: "applications",
                columns: ApplicationCandidate);

            migrationBuilder.CreateIndex(
                name: "IX_application_submissions_organization_id_application_id",
                table: "application_submissions",
                columns: ApplicationReference);

            migrationBuilder.CreateIndex(
                name: "IX_application_submissions_organization_id_candidate_id",
                table: "application_submissions",
                columns: ApplicationCandidate);

            migrationBuilder.CreateIndex(
                name: "IX_candidate_merge_history_organization_id_actor_membership_id",
                table: "candidate_merge_history",
                columns: ActorMembership);

            migrationBuilder.CreateIndex(
                name: "IX_candidate_merge_history_organization_id_source_id",
                table: "candidate_merge_history",
                columns: SourceCandidate,
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_candidate_merge_history_organization_id_target_id",
                table: "candidate_merge_history",
                columns: TargetCandidate);

            migrationBuilder.AddForeignKey(
                name: "FK_application_submissions_applications_organization_id_applic~",
                table: "application_submissions",
                columns: ApplicationReference,
                principalTable: "applications",
                principalColumns: OrganizationKey,
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_application_submissions_candidates_organization_id_candidat~",
                table: "application_submissions",
                columns: ApplicationCandidate,
                principalTable: "candidates",
                principalColumns: OrganizationKey,
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_candidates_candidates_organization_id_merged_into_candidate~",
                table: "candidates",
                columns: CanonicalCandidate,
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
                    IF EXISTS (SELECT 1 FROM candidate_merge_history) THEN
                        RAISE EXCEPTION 'Cannot downgrade while candidate merge history exists';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_application_submissions_applications_organization_id_applic~",
                table: "application_submissions");

            migrationBuilder.DropForeignKey(
                name: "FK_application_submissions_candidates_organization_id_candidat~",
                table: "application_submissions");

            migrationBuilder.DropForeignKey(
                name: "FK_candidates_candidates_organization_id_merged_into_candidate~",
                table: "candidates");

            migrationBuilder.DropTable(
                name: "candidate_merge_history");

            migrationBuilder.DropIndex(
                name: "IX_candidates_organization_id_merged_into_candidate_id",
                table: "candidates");

            migrationBuilder.DropCheckConstraint(
                name: "ck_candidates_merge",
                table: "candidates");

            migrationBuilder.DropCheckConstraint(
                name: "ck_candidates_version",
                table: "candidates");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_applications_organization_id_id",
                table: "applications");

            migrationBuilder.DropIndex(
                name: "IX_applications_organization_id_candidate_id",
                table: "applications");

            migrationBuilder.DropIndex(
                name: "IX_application_submissions_organization_id_application_id",
                table: "application_submissions");

            migrationBuilder.DropIndex(
                name: "IX_application_submissions_organization_id_candidate_id",
                table: "application_submissions");

            migrationBuilder.DropColumn(
                name: "merged_into_candidate_id",
                table: "candidates");

            migrationBuilder.DropColumn(
                name: "version",
                table: "candidates");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_applications_organization_id_candidate_id_id",
                table: "applications",
                columns: LegacyApplicationKey);

            migrationBuilder.CreateIndex(
                name: "IX_application_submissions_organization_id_candidate_id_applic~",
                table: "application_submissions",
                columns: LegacyApplicationReference);

            migrationBuilder.AddForeignKey(
                name: "FK_application_submissions_applications_organization_id_candid~",
                table: "application_submissions",
                columns: LegacyApplicationReference,
                principalTable: "applications",
                principalColumns: LegacyApplicationKey,
                onDelete: ReferentialAction.Restrict);
        }
    }
}
