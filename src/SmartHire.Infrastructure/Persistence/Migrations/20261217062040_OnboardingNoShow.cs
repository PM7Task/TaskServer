using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OnboardingNoShow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "no_show_at",
                table: "onboardings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "no_show_reason",
                table: "onboardings",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_onboarding_no_show",
                table: "onboardings",
                sql: "(status = 'NoShow' AND no_show_at IS NOT NULL AND no_show_at >= created_at\n    AND no_show_reason IS NOT NULL AND btrim(no_show_reason) <> '')\nOR (status <> 'NoShow' AND no_show_at IS NULL AND no_show_reason IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM onboardings WHERE status = 'NoShow') THEN
                        RAISE EXCEPTION 'Cannot roll back while onboarding no-show records exist';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropCheckConstraint(
                name: "ck_onboarding_no_show",
                table: "onboardings");

            migrationBuilder.DropColumn(
                name: "no_show_at",
                table: "onboardings");

            migrationBuilder.DropColumn(
                name: "no_show_reason",
                table: "onboardings");
        }
    }
}
