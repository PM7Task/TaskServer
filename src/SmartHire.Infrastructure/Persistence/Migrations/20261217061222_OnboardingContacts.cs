using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OnboardingContacts : Migration
    {
        private static readonly string[] OnboardingKey = ["organization_id", "id"];
        private static readonly string[] ContactOrder = ["organization_id", "onboarding_id", "position"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "onboarding_contacts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    onboarding_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_onboarding_contacts", x => x.id);
                    table.CheckConstraint("ck_onboarding_contacts_channel", "email IS NOT NULL OR phone IS NOT NULL");
                    table.CheckConstraint("ck_onboarding_contacts_name", "btrim(name) <> ''");
                    table.CheckConstraint("ck_onboarding_contacts_position", "position BETWEEN 0 AND 4");
                    table.ForeignKey(
                        name: "FK_onboarding_contacts_onboardings_organization_id_onboarding_~",
                        columns: x => new { x.organization_id, x.onboarding_id },
                        principalTable: "onboardings",
                        principalColumns: OnboardingKey);
                });

            migrationBuilder.CreateIndex(
                name: "IX_onboarding_contacts_organization_id_onboarding_id_position",
                table: "onboarding_contacts",
                columns: ContactOrder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM onboarding_contacts) THEN
                        RAISE EXCEPTION 'Cannot roll back while onboarding contacts exist';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "onboarding_contacts");
        }
    }
}
