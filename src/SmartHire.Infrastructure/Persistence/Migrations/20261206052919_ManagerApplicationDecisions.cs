using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ManagerApplicationDecisions : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] ApplicationKey = ["organization_id", "application_id"];
        private static readonly string[] MembershipKey = ["organization_id", "membership_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "application_decisions",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    decision = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_application_decisions", x => new { x.organization_id, x.application_id, x.version });
                    table.CheckConstraint("ck_application_decision_version", "version >= 2");
                    table.ForeignKey(
                        name: "FK_application_decisions_applications_organization_id_applicat~",
                        columns: x => new { x.organization_id, x.application_id },
                        principalTable: "applications",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_application_decisions_memberships_organization_id_membershi~",
                        columns: x => new { x.organization_id, x.membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_application_decisions_organization_id_application_id",
                table: "application_decisions",
                columns: ApplicationKey,
                unique: true,
                filter: "decision = 'Shortlist'");

            migrationBuilder.CreateIndex(
                name: "IX_application_decisions_organization_id_membership_id",
                table: "application_decisions",
                columns: MembershipKey);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM application_decisions) THEN
                        RAISE EXCEPTION 'Cannot remove application decisions while decision history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "application_decisions");
        }
    }
}
