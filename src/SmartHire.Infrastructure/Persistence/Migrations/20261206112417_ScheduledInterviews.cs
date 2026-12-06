using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScheduledInterviews : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] InterviewKey = ["organization_id", "interview_id"];
        private static readonly string[] MembershipKey = ["organization_id", "membership_id"];
        private static readonly string[] ApplicationKey = ["organization_id", "application_id"];
        private static readonly string[] ScheduleKey = ["organization_id", "start_at", "id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "interviews",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    mode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    location_or_join_url = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_interviews", x => x.id);
                    table.UniqueConstraint("AK_interviews_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_interview_time", "created_at <= start_at AND start_at < end_at");
                    table.CheckConstraint("ck_interview_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_interviews_applications_organization_id_application_id",
                        columns: x => new { x.organization_id, x.application_id },
                        principalTable: "applications",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "interview_reservations",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    interview_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    membership_id = table.Column<Guid>(type: "uuid", nullable: true),
                    start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_interview_reservations", x => new { x.organization_id, x.interview_id, x.subject_id });
                    table.CheckConstraint("ck_interview_reservation_time", "start_at < end_at");
                    table.ForeignKey(
                        name: "FK_interview_reservations_interviews_organization_id_interview~",
                        columns: x => new { x.organization_id, x.interview_id },
                        principalTable: "interviews",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_interview_reservations_memberships_organization_id_membersh~",
                        columns: x => new { x.organization_id, x.membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_interview_reservations_organization_id_interview_id",
                table: "interview_reservations",
                columns: InterviewKey,
                unique: true,
                filter: "membership_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_interview_reservations_organization_id_membership_id",
                table: "interview_reservations",
                columns: MembershipKey);

            migrationBuilder.CreateIndex(
                name: "IX_interviews_organization_id_application_id",
                table: "interviews",
                columns: ApplicationKey);

            migrationBuilder.CreateIndex(
                name: "IX_interviews_organization_id_start_at_id",
                table: "interviews",
                columns: ScheduleKey);

            migrationBuilder.Sql("""
                CREATE EXTENSION IF NOT EXISTS btree_gist;
                ALTER TABLE interview_reservations ADD CONSTRAINT ex_interview_reservation_overlap
                    EXCLUDE USING gist (
                        organization_id WITH =,
                        subject_id WITH =,
                        tstzrange(start_at, end_at, '[)') WITH &&
                    ) WHERE (released_at IS NULL);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM interviews) THEN
                        RAISE EXCEPTION 'Cannot remove interview scheduling while interviews exist.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "interview_reservations");

            migrationBuilder.DropTable(
                name: "interviews");
        }
    }
}
