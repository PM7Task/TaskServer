using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfferResponsesAndOnboarding : Migration
    {
        private static readonly string[] OfferApplicationPrincipalKey = ["organization_id", "id", "application_id"];
        private static readonly string[] RevisionKey = ["organization_id", "offer_id", "revision"];
        private static readonly string[] OfferKey = ["organization_id", "offer_id"];
        private static readonly string[] ExpiryKey = ["organization_id", "expires_at"];
        private static readonly string[] PendingKey = ["responded_at", "offer_id"];
        private static readonly string[] ApplicationKey = ["organization_id", "application_id"];
        private static readonly string[] OfferApplicationKey = ["organization_id", "offer_id", "application_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_offers_organization_id_id_application_id",
                table: "offers",
                columns: OfferApplicationPrincipalKey);

            migrationBuilder.CreateTable(
                name: "offer_responses",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    offer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    decision = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    responded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    notified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offer_responses", x => new { x.organization_id, x.offer_id });
                    table.CheckConstraint("ck_offer_response", "version > revision AND decision IN ('Accept', 'Decline')\n    AND (decision <> 'Decline' OR (reason IS NOT NULL AND btrim(reason) <> ''))");
                    table.ForeignKey(
                        name: "FK_offer_responses_offer_deliveries_organization_id_offer_id_r~",
                        columns: x => new { x.organization_id, x.offer_id, x.revision },
                        principalTable: "offer_deliveries",
                        principalColumns: RevisionKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "offer_response_requests",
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
                    table.PrimaryKey("PK_offer_response_requests", x => new { x.organization_id, x.user_id, x.key });
                    table.ForeignKey(
                        name: "FK_offer_response_requests_AspNetUsers_user_id",
                        column: x => x.user_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_offer_response_requests_offer_responses_organization_id_off~",
                        columns: x => new { x.organization_id, x.offer_id },
                        principalTable: "offer_responses",
                        principalColumns: OfferKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "onboardings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    offer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_onboardings", x => x.id);
                    table.CheckConstraint("ck_onboarding_status", "status IN ('Planned', 'InProgress', 'Ready', 'Started', 'NoShow', 'Cancelled')");
                    table.CheckConstraint("ck_onboarding_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_onboardings_offer_responses_organization_id_offer_id",
                        columns: x => new { x.organization_id, x.offer_id },
                        principalTable: "offer_responses",
                        principalColumns: OfferKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_onboardings_offers_organization_id_offer_id_application_id",
                        columns: x => new { x.organization_id, x.offer_id, x.application_id },
                        principalTable: "offers",
                        principalColumns: OfferApplicationPrincipalKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_offer_response_requests_organization_id_expires_at",
                table: "offer_response_requests",
                columns: ExpiryKey);

            migrationBuilder.CreateIndex(
                name: "IX_offer_response_requests_organization_id_offer_id",
                table: "offer_response_requests",
                columns: OfferKey);

            migrationBuilder.CreateIndex(
                name: "IX_offer_response_requests_user_id",
                table: "offer_response_requests",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_offer_responses_organization_id_offer_id_revision",
                table: "offer_responses",
                columns: RevisionKey);

            migrationBuilder.CreateIndex(
                name: "IX_offer_responses_responded_at_offer_id",
                table: "offer_responses",
                columns: PendingKey,
                filter: "notified_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_onboardings_organization_id_application_id",
                table: "onboardings",
                columns: ApplicationKey,
                unique: true,
                filter: "status IN ('Planned', 'InProgress', 'Ready', 'Started')");

            migrationBuilder.CreateIndex(
                name: "IX_onboardings_organization_id_offer_id",
                table: "onboardings",
                columns: OfferKey,
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_onboardings_organization_id_offer_id_application_id",
                table: "onboardings",
                columns: OfferApplicationKey);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM offer_responses) THEN
                        RAISE EXCEPTION 'Cannot remove offer responses while response history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "offer_response_requests");

            migrationBuilder.DropTable(
                name: "onboardings");

            migrationBuilder.DropTable(
                name: "offer_responses");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_offers_organization_id_id_application_id",
                table: "offers");
        }
    }
}
