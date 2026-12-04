using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StaffVacancyWorkflow : Migration
    {
        private static readonly string[] DepartmentKey = ["organization_id", "department_id"];
        private static readonly string[] ManagerKey = ["organization_id", "hiring_manager_membership_id"];
        private static readonly string[] OrganizationKey = ["organization_id", "id"];
        private static readonly string[] RecruiterKey = ["organization_id", "recruiter_membership_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "department_id",
                table: "vacancies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "hiring_manager_membership_id",
                table: "vacancies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "recruiter_membership_id",
                table: "vacancies",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_memberships_organization_id_id",
                table: "memberships",
                columns: OrganizationKey);

            migrationBuilder.CreateTable(
                name: "vacancy_activity",
                columns: table => new
                {
                    vacancy_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    actor_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vacancy_activity", x => new { x.vacancy_id, x.version });
                    table.ForeignKey(
                        name: "FK_vacancy_activity_memberships_actor_membership_id",
                        column: x => x.actor_membership_id,
                        principalTable: "memberships",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_vacancy_activity_vacancies_vacancy_id",
                        column: x => x.vacancy_id,
                        principalTable: "vacancies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_vacancies_organization_id_department_id",
                table: "vacancies",
                columns: DepartmentKey);

            migrationBuilder.CreateIndex(
                name: "IX_vacancies_organization_id_hiring_manager_membership_id",
                table: "vacancies",
                columns: ManagerKey);

            migrationBuilder.CreateIndex(
                name: "IX_vacancies_organization_id_recruiter_membership_id",
                table: "vacancies",
                columns: RecruiterKey);

            migrationBuilder.AddCheckConstraint(
                name: "ck_vacancies_assignments",
                table: "vacancies",
                sql: "(recruiter_membership_id IS NULL) = (hiring_manager_membership_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_vacancy_activity_actor_membership_id",
                table: "vacancy_activity",
                column: "actor_membership_id");

            migrationBuilder.AddForeignKey(
                name: "FK_vacancies_departments_organization_id_department_id",
                table: "vacancies",
                columns: DepartmentKey,
                principalTable: "departments",
                principalColumns: OrganizationKey,
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_vacancies_memberships_organization_id_hiring_manager_member~",
                table: "vacancies",
                columns: ManagerKey,
                principalTable: "memberships",
                principalColumns: OrganizationKey,
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_vacancies_memberships_organization_id_recruiter_membership_~",
                table: "vacancies",
                columns: RecruiterKey,
                principalTable: "memberships",
                principalColumns: OrganizationKey,
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_vacancies_departments_organization_id_department_id",
                table: "vacancies");

            migrationBuilder.DropForeignKey(
                name: "FK_vacancies_memberships_organization_id_hiring_manager_member~",
                table: "vacancies");

            migrationBuilder.DropForeignKey(
                name: "FK_vacancies_memberships_organization_id_recruiter_membership_~",
                table: "vacancies");

            migrationBuilder.DropTable(
                name: "vacancy_activity");

            migrationBuilder.DropIndex(
                name: "IX_vacancies_organization_id_department_id",
                table: "vacancies");

            migrationBuilder.DropIndex(
                name: "IX_vacancies_organization_id_hiring_manager_membership_id",
                table: "vacancies");

            migrationBuilder.DropIndex(
                name: "IX_vacancies_organization_id_recruiter_membership_id",
                table: "vacancies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_vacancies_assignments",
                table: "vacancies");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_memberships_organization_id_id",
                table: "memberships");

            migrationBuilder.DropColumn(
                name: "department_id",
                table: "vacancies");

            migrationBuilder.DropColumn(
                name: "hiring_manager_membership_id",
                table: "vacancies");

            migrationBuilder.DropColumn(
                name: "recruiter_membership_id",
                table: "vacancies");
        }
    }
}
