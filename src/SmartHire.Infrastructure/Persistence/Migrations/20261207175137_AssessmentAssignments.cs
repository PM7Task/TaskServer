using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssessmentAssignments : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] TemplateKey = ["organization_id", "template_id", "version"];
        private static readonly string[] AuthorKey = ["organization_id", "assigned_by_membership_id"];
        private static readonly string[] DeadlineKey = ["organization_id", "due_at", "id"];
        private static readonly string[] PinnedTemplateKey = ["organization_id", "template_id", "template_version"];
        private static readonly string[] OpenKey = ["organization_id", "application_id", "template_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "assessment_assignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_id = table.Column<Guid>(type: "uuid", nullable: false),
                    template_version = table.Column<int>(type: "integer", nullable: false),
                    assigned_by_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancellation_reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assessment_assignments", x => x.id);
                    table.CheckConstraint("ck_assessment_assignment_cancellation", "(status = 'Cancelled' AND cancelled_at IS NOT NULL AND assigned_at <= cancelled_at AND cancelled_at < due_at\n    AND cancellation_reason IS NOT NULL AND btrim(cancellation_reason) <> '')\nOR (status <> 'Cancelled' AND cancelled_at IS NULL AND cancellation_reason IS NULL)");
                    table.CheckConstraint("ck_assessment_assignment_deadline", "assigned_at < due_at");
                    table.CheckConstraint("ck_assessment_assignment_status", "status IN ('Assigned', 'Submitted', 'Reviewed', 'Expired', 'Cancelled')");
                    table.CheckConstraint("ck_assessment_assignment_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_assessment_assignments_applications_organization_id_applica~",
                        columns: x => new { x.organization_id, x.application_id },
                        principalTable: "applications",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_assessment_assignments_assessment_template_versions_organiz~",
                        columns: x => new { x.organization_id, x.template_id, x.template_version },
                        principalTable: "assessment_template_versions",
                        principalColumns: TemplateKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_assessment_assignments_memberships_organization_id_assigned~",
                        columns: x => new { x.organization_id, x.assigned_by_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_assessment_assignments_organization_id_assigned_by_membersh~",
                table: "assessment_assignments",
                columns: AuthorKey);

            migrationBuilder.CreateIndex(
                name: "IX_assessment_assignments_organization_id_due_at_id",
                table: "assessment_assignments",
                columns: DeadlineKey);

            migrationBuilder.CreateIndex(
                name: "IX_assessment_assignments_organization_id_template_id_template~",
                table: "assessment_assignments",
                columns: PinnedTemplateKey);

            migrationBuilder.CreateIndex(
                name: "ux_assessment_open_assignment",
                table: "assessment_assignments",
                columns: OpenKey,
                unique: true,
                filter: "status IN ('Assigned', 'Submitted')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM assessment_assignments) THEN
                        RAISE EXCEPTION 'Cannot remove assessment assignments while assignment history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "assessment_assignments");
        }
    }
}
