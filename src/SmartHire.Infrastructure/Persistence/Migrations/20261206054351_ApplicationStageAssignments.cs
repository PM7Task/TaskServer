using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationStageAssignments : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] CurrentAssigneeKey = ["organization_id", "stage_assignee_membership_id"];
        private static readonly string[] ChangedByKey = ["organization_id", "changed_by_membership_id"];
        private static readonly string[] AssigneeKey = ["organization_id", "membership_id"];
        private static readonly string[] PreviousAssigneeKey = ["organization_id", "previous_membership_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "stage_assignee_membership_id",
                table: "applications",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "application_stage_assignments",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    stage_id = table.Column<Guid>(type: "uuid", nullable: false),
                    changed_by_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    previous_membership_id = table.Column<Guid>(type: "uuid", nullable: true),
                    membership_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_application_stage_assignments", x => new { x.organization_id, x.application_id, x.version });
                    table.CheckConstraint("ck_application_stage_assignment_change", "previous_membership_id IS DISTINCT FROM membership_id");
                    table.CheckConstraint("ck_application_stage_assignment_version", "version >= 2");
                    table.ForeignKey(
                        name: "FK_application_stage_assignments_applications_organization_id_~",
                        columns: x => new { x.organization_id, x.application_id },
                        principalTable: "applications",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_application_stage_assignments_memberships_organization_id_c~",
                        columns: x => new { x.organization_id, x.changed_by_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_application_stage_assignments_memberships_organization_id_m~",
                        columns: x => new { x.organization_id, x.membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_application_stage_assignments_memberships_organization_id_p~",
                        columns: x => new { x.organization_id, x.previous_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_applications_organization_id_stage_assignee_membership_id",
                table: "applications",
                columns: CurrentAssigneeKey);

            migrationBuilder.AddCheckConstraint(
                name: "ck_applications_stage_assignee",
                table: "applications",
                sql: "stage_assignee_membership_id IS NULL OR stage_assignee_role IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_application_stage_assignments_organization_id_changed_by_me~",
                table: "application_stage_assignments",
                columns: ChangedByKey);

            migrationBuilder.CreateIndex(
                name: "IX_application_stage_assignments_organization_id_membership_id",
                table: "application_stage_assignments",
                columns: AssigneeKey);

            migrationBuilder.CreateIndex(
                name: "IX_application_stage_assignments_organization_id_previous_memb~",
                table: "application_stage_assignments",
                columns: PreviousAssigneeKey);

            migrationBuilder.AddForeignKey(
                name: "FK_applications_memberships_organization_id_stage_assignee_mem~",
                table: "applications",
                columns: CurrentAssigneeKey,
                principalTable: "memberships",
                principalColumns: TenantKey,
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM application_stage_assignments) THEN
                        RAISE EXCEPTION 'Cannot remove stage assignments while assignment history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_applications_memberships_organization_id_stage_assignee_mem~",
                table: "applications");

            migrationBuilder.DropTable(
                name: "application_stage_assignments");

            migrationBuilder.DropIndex(
                name: "IX_applications_organization_id_stage_assignee_membership_id",
                table: "applications");

            migrationBuilder.DropCheckConstraint(
                name: "ck_applications_stage_assignee",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "stage_assignee_membership_id",
                table: "applications");
        }
    }
}
