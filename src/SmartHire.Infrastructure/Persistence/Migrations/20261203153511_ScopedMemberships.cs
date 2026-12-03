using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScopedMemberships : Migration
    {
        private static readonly string[] ScopeColumns = ["organization_id", "department_id"];
        private static readonly string[] DepartmentKey = ["organization_id", "id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "membership_version",
                table: "refresh_sessions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "department_id",
                table: "memberships",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_active",
                table: "memberships",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "version",
                table: "memberships",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("UPDATE refresh_sessions SET membership_version = 1 WHERE membership_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_memberships_organization_id_department_id",
                table: "memberships",
                columns: ScopeColumns);

            migrationBuilder.AddCheckConstraint(
                name: "ck_memberships_admin_scope",
                table: "memberships",
                sql: "role <> 'Admin' OR department_id IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_memberships_version",
                table: "memberships",
                sql: "version >= 1");

            migrationBuilder.AddForeignKey(
                name: "FK_memberships_departments_organization_id_department_id",
                table: "memberships",
                columns: ScopeColumns,
                principalTable: "departments",
                principalColumns: DepartmentKey,
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_memberships_departments_organization_id_department_id",
                table: "memberships");

            migrationBuilder.DropIndex(
                name: "IX_memberships_organization_id_department_id",
                table: "memberships");

            migrationBuilder.DropCheckConstraint(
                name: "ck_memberships_admin_scope",
                table: "memberships");

            migrationBuilder.DropCheckConstraint(
                name: "ck_memberships_version",
                table: "memberships");

            migrationBuilder.DropColumn(
                name: "membership_version",
                table: "refresh_sessions");

            migrationBuilder.DropColumn(
                name: "department_id",
                table: "memberships");

            migrationBuilder.DropColumn(
                name: "is_active",
                table: "memberships");

            migrationBuilder.DropColumn(
                name: "version",
                table: "memberships");
        }
    }
}
