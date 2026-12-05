using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApplicationStageTransitions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "transition_reason",
                table: "stage_history",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "rejection_reason",
                table: "applications",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "stage_assignee_role",
                table: "applications",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "stage_due_at",
                table: "applications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE applications AS a
                SET stage_due_at = a.created_at + make_interval(hours => s.sla_hours),
                    stage_assignee_role = s.assignee_role
                FROM pipeline_template_stages AS s
                WHERE a.organization_id = s.organization_id
                  AND a.pipeline_template_id = s.template_id
                  AND a.pipeline_template_version = s.version
                  AND a.pipeline_entry_stage_id = s.stage_id
                  AND a.stage_id = s.stage_id
                  AND a.canonical_stage = 'New'
                  AND a.status_reason IS DISTINCT FROM 'application_transferred';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM stage_history WHERE canonical_stage NOT IN ('New', 'Withdrawn')) THEN
                        RAISE EXCEPTION 'Cannot remove application stage transitions while transition history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropColumn(
                name: "transition_reason",
                table: "stage_history");

            migrationBuilder.DropColumn(
                name: "rejection_reason",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "stage_assignee_role",
                table: "applications");

            migrationBuilder.DropColumn(
                name: "stage_due_at",
                table: "applications");
        }
    }
}
