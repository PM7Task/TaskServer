using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CandidateSegments : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] SegmentOrder = ["organization_id", "membership_id", "updated_at", "id"];
        private static readonly string[] VacancyReference = ["organization_id", "vacancy_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "candidate_segments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    search = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    vacancy_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    linked_account = table.Column<bool>(type: "boolean", nullable: true),
                    tag = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    in_reserve = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_candidate_segments", x => x.id);
                    table.CheckConstraint("ck_candidate_segments_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_candidate_segments_memberships_organization_id_membership_id",
                        columns: x => new { x.organization_id, x.membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_candidate_segments_vacancies_organization_id_vacancy_id",
                        columns: x => new { x.organization_id, x.vacancy_id },
                        principalTable: "vacancies",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_candidate_segments_organization_id_membership_id_updated_at~",
                table: "candidate_segments",
                columns: SegmentOrder);

            migrationBuilder.CreateIndex(
                name: "IX_candidate_segments_organization_id_vacancy_id",
                table: "candidate_segments",
                columns: VacancyReference);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "candidate_segments");
        }
    }
}
