using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BulkApplicationTransitions : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] ExpiryKey = ["organization_id", "expires_at"];
        private static readonly string[] MembershipKey = ["organization_id", "membership_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bulk_application_transitions",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<Guid>(type: "uuid", nullable: false),
                    membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    receipt = table.Column<string>(type: "jsonb", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bulk_application_transitions", x => new { x.organization_id, x.user_id, x.idempotency_key });
                    table.ForeignKey(
                        name: "FK_bulk_application_transitions_AspNetUsers_user_id",
                        column: x => x.user_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_bulk_application_transitions_memberships_organization_id_me~",
                        columns: x => new { x.organization_id, x.membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_bulk_application_transitions_organization_id_expires_at",
                table: "bulk_application_transitions",
                columns: ExpiryKey);

            migrationBuilder.CreateIndex(
                name: "IX_bulk_application_transitions_organization_id_membership_id",
                table: "bulk_application_transitions",
                columns: MembershipKey);

            migrationBuilder.CreateIndex(
                name: "IX_bulk_application_transitions_user_id",
                table: "bulk_application_transitions",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM bulk_application_transitions WHERE expires_at > CURRENT_TIMESTAMP) THEN
                        RAISE EXCEPTION 'Cannot remove unexpired bulk transition receipts.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "bulk_application_transitions");
        }
    }
}
