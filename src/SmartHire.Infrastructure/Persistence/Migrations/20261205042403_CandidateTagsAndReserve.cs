using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CandidateTagsAndReserve : Migration
    {
        private static readonly string[] CandidateKey = ["organization_id", "id"];
        private static readonly string[] TagIndex = ["organization_id", "candidate_id", "normalized_name"];
        private static readonly string[] ReserveIndex = ["organization_id", "candidate_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "candidate_tags",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    candidate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    normalized_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_candidate_tags", x => x.id);
                    table.ForeignKey(
                        name: "FK_candidate_tags_candidates_organization_id_candidate_id",
                        columns: x => new { x.organization_id, x.candidate_id },
                        principalTable: "candidates",
                        principalColumns: CandidateKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reserve_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    candidate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    exited_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reserve_entries", x => x.id);
                    table.CheckConstraint("ck_reserve_entries_dates", "exited_at IS NULL OR exited_at >= entered_at");
                    table.ForeignKey(
                        name: "FK_reserve_entries_candidates_organization_id_candidate_id",
                        columns: x => new { x.organization_id, x.candidate_id },
                        principalTable: "candidates",
                        principalColumns: CandidateKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_candidate_tags_organization_id_candidate_id_normalized_name",
                table: "candidate_tags",
                columns: TagIndex,
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_reserve_entries_organization_id_candidate_id",
                table: "reserve_entries",
                columns: ReserveIndex,
                unique: true,
                filter: "exited_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "candidate_tags");

            migrationBuilder.DropTable(
                name: "reserve_entries");
        }
    }
}
