using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationTransfers : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] CandidateVacancyKey = ["candidate_id", "vacancy_id"];
        private static readonly string[] ActorKey = ["organization_id", "actor_membership_id"];
        private static readonly string[] SourceKey = ["organization_id", "source_application_id"];
        private static readonly string[] TargetKey = ["organization_id", "target_application_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_applications_candidate_id_vacancy_id",
                table: "applications");

            migrationBuilder.CreateTable(
                name: "application_transfers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_application_transfers", x => x.id);
                    table.CheckConstraint("ck_application_transfer_pair", "source_application_id <> target_application_id");
                    table.ForeignKey(
                        name: "FK_application_transfers_applications_organization_id_source_a~",
                        columns: x => new { x.organization_id, x.source_application_id },
                        principalTable: "applications",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_application_transfers_applications_organization_id_target_a~",
                        columns: x => new { x.organization_id, x.target_application_id },
                        principalTable: "applications",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_application_transfers_memberships_organization_id_actor_mem~",
                        columns: x => new { x.organization_id, x.actor_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_applications_candidate_id_vacancy_id",
                table: "applications",
                columns: CandidateVacancyKey,
                unique: true,
                filter: "canonical_stage NOT IN ('Hired', 'Rejected', 'Withdrawn') AND status_reason IS DISTINCT FROM 'application_transferred'");

            migrationBuilder.CreateIndex(
                name: "IX_application_transfers_organization_id_actor_membership_id",
                table: "application_transfers",
                columns: ActorKey);

            migrationBuilder.CreateIndex(
                name: "IX_application_transfers_organization_id_source_application_id",
                table: "application_transfers",
                columns: SourceKey,
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_application_transfers_organization_id_target_application_id",
                table: "application_transfers",
                columns: TargetKey,
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM application_transfers) THEN
                        RAISE EXCEPTION 'Cannot remove application transfers while transfer history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "application_transfers");

            migrationBuilder.DropIndex(
                name: "IX_applications_candidate_id_vacancy_id",
                table: "applications");

            migrationBuilder.CreateIndex(
                name: "IX_applications_candidate_id_vacancy_id",
                table: "applications",
                columns: CandidateVacancyKey,
                unique: true,
                filter: "canonical_stage NOT IN ('Hired', 'Rejected', 'Withdrawn')");
        }
    }
}
