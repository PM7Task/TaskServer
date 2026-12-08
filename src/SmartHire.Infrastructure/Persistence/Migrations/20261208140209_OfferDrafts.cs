using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfferDrafts : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] TemplateKey = ["organization_id", "template_id", "version"];
        private static readonly string[] AuthorKey = ["organization_id", "author_membership_id"];
        private static readonly string[] PinnedTemplateKey = ["organization_id", "template_id", "template_version"];
        private static readonly string[] UpdatedKey = ["organization_id", "updated_at", "id"];
        private static readonly string[] ApplicationKey = ["organization_id", "application_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "offers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offers", x => x.id);
                    table.UniqueConstraint("AK_offers_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_offer_status", "status IN ('Draft', 'PendingApproval', 'Approved', 'Sent', 'Accepted', 'Declined', 'Expired', 'Withdrawn')");
                    table.CheckConstraint("ck_offer_updated", "created_at <= updated_at");
                    table.CheckConstraint("ck_offer_version", "revision >= 1 AND version >= revision");
                    table.ForeignKey(
                        name: "FK_offers_applications_organization_id_application_id",
                        columns: x => new { x.organization_id, x.application_id },
                        principalTable: "applications",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "offer_versions",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    offer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    compensation_minor = table.Column<long>(type: "bigint", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    conditions = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    author_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: true),
                    template_version = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offer_versions", x => new { x.organization_id, x.offer_id, x.revision });
                    table.CheckConstraint("ck_offer_revision_expiry", "expires_at IS NULL OR created_at < expires_at");
                    table.CheckConstraint("ck_offer_revision_template", "num_nonnulls(template_id, template_version) IN (0, 2)");
                    table.CheckConstraint("ck_offer_revision_terms", "revision >= 1 AND compensation_minor > 0 AND currency ~ '^[A-Z]{3}$' AND btrim(conditions) <> ''");
                    table.ForeignKey(
                        name: "FK_offer_versions_memberships_organization_id_author_membershi~",
                        columns: x => new { x.organization_id, x.author_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_offer_versions_offer_template_versions_organization_id_temp~",
                        columns: x => new { x.organization_id, x.template_id, x.template_version },
                        principalTable: "offer_template_versions",
                        principalColumns: TemplateKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_offer_versions_offers_organization_id_offer_id",
                        columns: x => new { x.organization_id, x.offer_id },
                        principalTable: "offers",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_offer_versions_organization_id_author_membership_id",
                table: "offer_versions",
                columns: AuthorKey);

            migrationBuilder.CreateIndex(
                name: "IX_offer_versions_organization_id_template_id_template_version",
                table: "offer_versions",
                columns: PinnedTemplateKey);

            migrationBuilder.CreateIndex(
                name: "IX_offers_organization_id_updated_at_id",
                table: "offers",
                columns: UpdatedKey);

            migrationBuilder.CreateIndex(
                name: "ux_offer_current_application",
                table: "offers",
                columns: ApplicationKey,
                unique: true,
                filter: "status IN ('Draft', 'PendingApproval', 'Approved', 'Sent', 'Accepted')");

            migrationBuilder.Sql("""
                ALTER TABLE offers
                ADD CONSTRAINT fk_offers_current_revision FOREIGN KEY (organization_id, id, revision)
                REFERENCES offer_versions (organization_id, offer_id, revision) DEFERRABLE INITIALLY DEFERRED;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM offers) THEN
                        RAISE EXCEPTION 'Cannot remove offer drafts while offer history exists.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey("fk_offers_current_revision", "offers");

            migrationBuilder.DropTable(
                name: "offer_versions");

            migrationBuilder.DropTable(
                name: "offers");
        }
    }
}
