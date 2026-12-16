using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OnboardingChecklist : Migration
    {
        private static readonly string[] OrganizationAndId = ["organization_id", "id"];
        private static readonly string[] OrganizationAndAssignee = ["organization_id", "assignee_membership_id"];
        private static readonly string[] OrganizationOnboardingAndDate = ["organization_id", "onboarding_id", "created_at"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_onboardings_organization_id_id",
                table: "onboardings",
                columns: OrganizationAndId);

            migrationBuilder.CreateTable(
                name: "onboarding_tasks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    onboarding_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assignee_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    required = table.Column<bool>(type: "boolean", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_onboarding_tasks", x => x.id);
                    table.CheckConstraint("ck_onboarding_tasks_completion", "completed_at IS NULL OR completed_at >= created_at");
                    table.CheckConstraint("ck_onboarding_tasks_title", "btrim(title) <> ''");
                    table.CheckConstraint("ck_onboarding_tasks_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_onboarding_tasks_memberships_organization_id_assignee_membe~",
                        columns: x => new { x.organization_id, x.assignee_membership_id },
                        principalTable: "memberships",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_onboarding_tasks_onboardings_organization_id_onboarding_id",
                        columns: x => new { x.organization_id, x.onboarding_id },
                        principalTable: "onboardings",
                        principalColumns: OrganizationAndId,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_onboarding_tasks_organization_id_assignee_membership_id",
                table: "onboarding_tasks",
                columns: OrganizationAndAssignee);

            migrationBuilder.CreateIndex(
                name: "IX_onboarding_tasks_organization_id_onboarding_id_created_at",
                table: "onboarding_tasks",
                columns: OrganizationOnboardingAndDate);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM onboarding_tasks) THEN
                        RAISE EXCEPTION 'Cannot roll back while onboarding tasks exist';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "onboarding_tasks");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_onboardings_organization_id_id",
                table: "onboardings");
        }
    }
}
