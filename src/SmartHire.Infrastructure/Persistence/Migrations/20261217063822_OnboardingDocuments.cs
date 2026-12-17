using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OnboardingDocuments : Migration
    {
        private static readonly string[] DocumentScope = ["organization_id", "onboarding_id"];
        private static readonly string[] OnboardingKey = ["organization_id", "id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_documents_purpose",
                table: "documents");

            migrationBuilder.AddColumn<Guid>(
                name: "onboarding_id",
                table: "documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "organization_id",
                table: "documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_documents_organization_id_onboarding_id",
                table: "documents",
                columns: DocumentScope);

            migrationBuilder.AddCheckConstraint(
                name: "ck_documents_purpose",
                table: "documents",
                sql: "(purpose = 'Resume' AND organization_id IS NULL AND onboarding_id IS NULL)\nOR (purpose = 'Onboarding' AND organization_id IS NOT NULL AND onboarding_id IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_documents_onboardings_organization_id_onboarding_id",
                table: "documents",
                columns: DocumentScope,
                principalTable: "onboardings",
                principalColumns: OnboardingKey,
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM documents WHERE purpose = 'Onboarding') THEN
                        RAISE EXCEPTION 'Cannot roll back while onboarding documents exist';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_documents_onboardings_organization_id_onboarding_id",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "IX_documents_organization_id_onboarding_id",
                table: "documents");

            migrationBuilder.DropCheckConstraint(
                name: "ck_documents_purpose",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "onboarding_id",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "organization_id",
                table: "documents");

            migrationBuilder.AddCheckConstraint(
                name: "ck_documents_purpose",
                table: "documents",
                sql: "purpose = 'Resume'");
        }
    }
}
