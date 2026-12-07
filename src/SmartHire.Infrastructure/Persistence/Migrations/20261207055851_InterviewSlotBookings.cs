using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InterviewSlotBookings : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] SlotKey = ["organization_id", "interview_id", "id"];
        private static readonly string[] ExpiryKey = ["organization_id", "expires_at"];
        private static readonly string[] BookingSlotKey = ["organization_id", "interview_id", "slot_id"];
        private static readonly string[] IntervalKey = ["organization_id", "interview_id", "start_at", "end_at"];
        private static readonly string[] InterviewKey = ["organization_id", "interview_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE interview_reservations DROP CONSTRAINT ex_interview_reservation_overlap;");

            migrationBuilder.DropCheckConstraint(
                name: "ck_interview_time",
                table: "interviews");

            migrationBuilder.DropCheckConstraint(
                name: "ck_interview_reservation_time",
                table: "interview_reservations");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "start_at",
                table: "interviews",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "end_at",
                table: "interviews",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "start_at",
                table: "interview_reservations",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "end_at",
                table: "interview_reservations",
                type: "timestamp with time zone",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone");

            migrationBuilder.CreateTable(
                name: "interview_slots",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    interview_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_interview_slots", x => new { x.organization_id, x.interview_id, x.id });
                    table.CheckConstraint("ck_interview_slot_time", "start_at < end_at");
                    table.ForeignKey(
                        name: "FK_interview_slots_interviews_organization_id_interview_id",
                        columns: x => new { x.organization_id, x.interview_id },
                        principalTable: "interviews",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "interview_booking_requests",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<Guid>(type: "uuid", nullable: false),
                    interview_id = table.Column<Guid>(type: "uuid", nullable: false),
                    slot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    interview_version = table.Column<int>(type: "integer", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_interview_booking_requests", x => new { x.organization_id, x.user_id, x.idempotency_key });
                    table.ForeignKey(
                        name: "FK_interview_booking_requests_AspNetUsers_user_id",
                        column: x => x.user_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_interview_booking_requests_interview_slots_organization_id_~",
                        columns: x => new { x.organization_id, x.interview_id, x.slot_id },
                        principalTable: "interview_slots",
                        principalColumns: SlotKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "slot_bookings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    interview_id = table.Column<Guid>(type: "uuid", nullable: false),
                    slot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_slot_bookings", x => x.id);
                    table.ForeignKey(
                        name: "FK_slot_bookings_interview_slots_organization_id_interview_id_~",
                        columns: x => new { x.organization_id, x.interview_id, x.slot_id },
                        principalTable: "interview_slots",
                        principalColumns: SlotKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_interview_time",
                table: "interviews",
                sql: "(start_at IS NULL AND end_at IS NULL) OR (start_at IS NOT NULL AND end_at IS NOT NULL AND created_at <= start_at AND start_at < end_at)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_interview_reservation_time",
                table: "interview_reservations",
                sql: "(start_at IS NULL AND end_at IS NULL) OR (start_at IS NOT NULL AND end_at IS NOT NULL AND start_at < end_at)");

            migrationBuilder.CreateIndex(
                name: "IX_interview_booking_requests_organization_id_expires_at",
                table: "interview_booking_requests",
                columns: ExpiryKey);

            migrationBuilder.CreateIndex(
                name: "IX_interview_booking_requests_organization_id_interview_id_slo~",
                table: "interview_booking_requests",
                columns: BookingSlotKey);

            migrationBuilder.CreateIndex(
                name: "IX_interview_booking_requests_user_id",
                table: "interview_booking_requests",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_interview_slots_organization_id_interview_id_start_at_end_at",
                table: "interview_slots",
                columns: IntervalKey,
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_slot_bookings_organization_id_interview_id",
                table: "slot_bookings",
                columns: InterviewKey,
                unique: true,
                filter: "cancelled_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_slot_bookings_organization_id_interview_id_slot_id",
                table: "slot_bookings",
                columns: BookingSlotKey);

            migrationBuilder.Sql("""
                ALTER TABLE interview_reservations ADD CONSTRAINT ex_interview_reservation_overlap
                    EXCLUDE USING gist (
                        organization_id WITH =,
                        subject_id WITH =,
                        tstzrange(start_at, end_at, '[)') WITH &&
                    ) WHERE (released_at IS NULL AND start_at IS NOT NULL);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM interview_slots) OR EXISTS (SELECT 1 FROM interviews WHERE start_at IS NULL) THEN
                        RAISE EXCEPTION 'Cannot remove interview slots while slot data or unscheduled interviews exist.';
                    END IF;
                END $$;
                """);

            migrationBuilder.Sql("ALTER TABLE interview_reservations DROP CONSTRAINT ex_interview_reservation_overlap;");

            migrationBuilder.DropTable(
                name: "interview_booking_requests");

            migrationBuilder.DropTable(
                name: "slot_bookings");

            migrationBuilder.DropTable(
                name: "interview_slots");

            migrationBuilder.DropCheckConstraint(
                name: "ck_interview_time",
                table: "interviews");

            migrationBuilder.DropCheckConstraint(
                name: "ck_interview_reservation_time",
                table: "interview_reservations");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "start_at",
                table: "interviews",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "end_at",
                table: "interviews",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "start_at",
                table: "interview_reservations",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "end_at",
                table: "interview_reservations",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamp with time zone",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_interview_time",
                table: "interviews",
                sql: "created_at <= start_at AND start_at < end_at");

            migrationBuilder.AddCheckConstraint(
                name: "ck_interview_reservation_time",
                table: "interview_reservations",
                sql: "start_at < end_at");

            migrationBuilder.Sql("""
                ALTER TABLE interview_reservations ADD CONSTRAINT ex_interview_reservation_overlap
                    EXCLUDE USING gist (
                        organization_id WITH =,
                        subject_id WITH =,
                        tstzrange(start_at, end_at, '[)') WITH &&
                    ) WHERE (released_at IS NULL);
                """);
        }
    }
}
