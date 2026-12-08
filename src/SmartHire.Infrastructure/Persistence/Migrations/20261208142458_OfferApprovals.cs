using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfferApprovals : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] RevisionKey = ["organization_id", "offer_id", "revision"];
        private static readonly string[] AuthorKey = ["organization_id", "author_membership_id"];
        private static readonly string[] ApprovalKey = ["organization_id", "offer_id", "revision", "version"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "offer_approvals",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    offer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    author_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_offer_approvals", x => new { x.organization_id, x.offer_id, x.version });
                    table.CheckConstraint("ck_offer_approval_action", "version > revision AND\n((action = 'Rejected' AND reason IS NOT NULL AND btrim(reason) <> '')\n    OR (action IN ('Approved', 'Submitted') AND reason IS NULL))");
                    table.ForeignKey(
                        name: "FK_offer_approvals_memberships_organization_id_author_membersh~",
                        columns: x => new { x.organization_id, x.author_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_offer_approvals_offer_versions_organization_id_offer_id_rev~",
                        columns: x => new { x.organization_id, x.offer_id, x.revision },
                        principalTable: "offer_versions",
                        principalColumns: RevisionKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_offer_approvals_organization_id_author_membership_id",
                table: "offer_approvals",
                columns: AuthorKey);

            migrationBuilder.CreateIndex(
                name: "IX_offer_approvals_organization_id_offer_id_revision_version",
                table: "offer_approvals",
                columns: ApprovalKey);

            migrationBuilder.Sql("""
                CREATE UNIQUE INDEX ux_offer_approval_revision_action
                ON offer_approvals (organization_id, offer_id, revision, (action = 'Submitted'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM offer_approvals) THEN
                        RAISE EXCEPTION 'Cannot remove offer approvals while approval history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "offer_approvals");
        }
    }
}
