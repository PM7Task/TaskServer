using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationOutbox : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] StageHistoryKey = ["application_id", "version"];
        private static readonly string[] ApplicationKey = ["organization_id", "application_id"];
        private static readonly string[] MembershipKey = ["organization_id", "membership_id"];
        private static readonly string[] InboxKey = ["user_id", "membership_id", "created_at", "id"];
        private static readonly string[] DeliveryKey = ["available_at", "id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    membership_id = table.Column<Guid>(type: "uuid", nullable: true),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    stage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notifications", x => x.id);
                    table.ForeignKey(
                        name: "FK_notifications_AspNetUsers_user_id",
                        column: x => x.user_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_notifications_applications_organization_id_application_id",
                        columns: x => new { x.organization_id, x.application_id },
                        principalTable: "applications",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_notifications_memberships_organization_id_membership_id",
                        columns: x => new { x.organization_id, x.membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    candidate_id = table.Column<Guid>(type: "uuid", nullable: false),
                    @event = table.Column<string>(name: "event", type: "character varying(32)", maxLength: 32, nullable: false),
                    stage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    available_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    dead_lettered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outbox_messages", x => x.id);
                    table.CheckConstraint("ck_outbox_attempts", "attempts >= 0");
                    table.CheckConstraint("ck_outbox_result", "num_nonnulls(processed_at, dead_lettered_at) <= 1");
                    table.ForeignKey(
                        name: "FK_outbox_messages_applications_organization_id_application_id",
                        columns: x => new { x.organization_id, x.application_id },
                        principalTable: "applications",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_outbox_messages_stage_history_application_id_version",
                        columns: x => new { x.application_id, x.version },
                        principalTable: "stage_history",
                        principalColumns: StageHistoryKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_notifications_organization_id_application_id",
                table: "notifications",
                columns: ApplicationKey);

            migrationBuilder.CreateIndex(
                name: "IX_notifications_organization_id_membership_id",
                table: "notifications",
                columns: MembershipKey);

            migrationBuilder.CreateIndex(
                name: "IX_notifications_user_id_membership_id_created_at_id",
                table: "notifications",
                columns: InboxKey);

            migrationBuilder.CreateIndex(
                name: "IX_outbox_messages_application_id_version",
                table: "outbox_messages",
                columns: StageHistoryKey,
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_outbox_messages_available_at_id",
                table: "outbox_messages",
                columns: DeliveryKey,
                filter: "processed_at IS NULL AND dead_lettered_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_outbox_messages_organization_id_application_id",
                table: "outbox_messages",
                columns: ApplicationKey);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM outbox_messages) OR EXISTS (SELECT 1 FROM notifications) THEN
                        RAISE EXCEPTION 'Cannot remove the application outbox while events or notifications exist.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "outbox_messages");
        }
    }
}
