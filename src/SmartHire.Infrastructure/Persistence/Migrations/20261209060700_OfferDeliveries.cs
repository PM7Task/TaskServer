using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfferDeliveries : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] RevisionKey = ["organization_id", "offer_id", "revision"];
        private static readonly string[] SenderKey = ["organization_id", "sender_membership_id"];
        private static readonly string[] RecipientKey = ["recipient_user_id", "sent_at", "offer_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "offer_deliveries",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    offer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    recipient_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sender_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offer_deliveries", x => new { x.organization_id, x.offer_id, x.revision });
                    table.CheckConstraint("ck_offer_delivery_version", "version > revision");
                    table.ForeignKey(
                        name: "FK_offer_deliveries_AspNetUsers_recipient_user_id",
                        column: x => x.recipient_user_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_offer_deliveries_memberships_organization_id_sender_members~",
                        columns: x => new { x.organization_id, x.sender_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_offer_deliveries_offer_versions_organization_id_offer_id_re~",
                        columns: x => new { x.organization_id, x.offer_id, x.revision },
                        principalTable: "offer_versions",
                        principalColumns: RevisionKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_offer_deliveries_organization_id_sender_membership_id",
                table: "offer_deliveries",
                columns: SenderKey);

            migrationBuilder.CreateIndex(
                name: "IX_offer_deliveries_recipient_user_id_sent_at_offer_id",
                table: "offer_deliveries",
                columns: RecipientKey);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM offer_deliveries) THEN
                        RAISE EXCEPTION 'Cannot remove offer deliveries while delivery history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "offer_deliveries");
        }
    }
}
