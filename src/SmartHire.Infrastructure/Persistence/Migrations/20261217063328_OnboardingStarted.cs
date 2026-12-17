using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OnboardingStarted : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "started_at",
                table: "onboardings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_onboarding_started",
                table: "onboardings",
                sql: "(status = 'Started' AND started_at IS NOT NULL AND started_at >= created_at)\nOR (status <> 'Started' AND started_at IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM onboardings WHERE status = 'Started') THEN
                        RAISE EXCEPTION 'Cannot roll back while confirmed onboarding starts exist';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "ck_onboarding_started",
                table: "onboardings");

            migrationBuilder.DropColumn(
                name: "started_at",
                table: "onboardings");
        }
    }
}
