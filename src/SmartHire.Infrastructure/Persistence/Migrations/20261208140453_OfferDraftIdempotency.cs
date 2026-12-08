using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfferDraftIdempotency : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] ExpiryKey = ["organization_id", "expires_at"];
        private static readonly string[] OfferKey = ["organization_id", "offer_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "offer_draft_requests",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<Guid>(type: "uuid", nullable: false),
                    offer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offer_draft_requests", x => new { x.organization_id, x.user_id, x.key });
                    table.ForeignKey(
                        name: "FK_offer_draft_requests_AspNetUsers_user_id",
                        column: x => x.user_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_offer_draft_requests_offers_organization_id_offer_id",
                        columns: x => new { x.organization_id, x.offer_id },
                        principalTable: "offers",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_offer_draft_requests_organization_id_expires_at",
                table: "offer_draft_requests",
                columns: ExpiryKey);

            migrationBuilder.CreateIndex(
                name: "IX_offer_draft_requests_organization_id_offer_id",
                table: "offer_draft_requests",
                columns: OfferKey);

            migrationBuilder.CreateIndex(
                name: "IX_offer_draft_requests_user_id",
                table: "offer_draft_requests",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "offer_draft_requests");
        }
    }
}
