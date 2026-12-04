using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VacancyRecruiterReassignment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "assigned_recruiter_membership_id",
                table: "vacancy_activity",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_vacancy_activity_assigned_recruiter_membership_id",
                table: "vacancy_activity",
                column: "assigned_recruiter_membership_id");

            migrationBuilder.AddForeignKey(
                name: "FK_vacancy_activity_memberships_assigned_recruiter_membership_~",
                table: "vacancy_activity",
                column: "assigned_recruiter_membership_id",
                principalTable: "memberships",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_vacancy_activity_memberships_assigned_recruiter_membership_~",
                table: "vacancy_activity");

            migrationBuilder.DropIndex(
                name: "IX_vacancy_activity_assigned_recruiter_membership_id",
                table: "vacancy_activity");

            migrationBuilder.DropColumn(
                name: "assigned_recruiter_membership_id",
                table: "vacancy_activity");
        }
    }
}
