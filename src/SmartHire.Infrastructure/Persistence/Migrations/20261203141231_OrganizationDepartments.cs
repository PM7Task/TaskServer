using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationDepartments : Migration
    {
        private static readonly string[] DepartmentKeyColumns = ["organization_id", "id"];
        private static readonly string[] DepartmentParentColumns = ["organization_id", "parent_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "departments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_departments", x => x.id);
                    table.UniqueConstraint("AK_departments_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_departments_name", "length(btrim(name)) > 0");
                    table.CheckConstraint("ck_departments_parent_not_self", "parent_id <> id");
                    table.CheckConstraint("ck_departments_timestamps", "updated_at >= created_at");
                    table.CheckConstraint("ck_departments_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_departments_departments_organization_id_parent_id",
                        columns: x => new { x.organization_id, x.parent_id },
                        principalTable: "departments",
                        principalColumns: DepartmentKeyColumns,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_departments_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_departments_organization_id_parent_id",
                table: "departments",
                columns: DepartmentParentColumns);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "departments");
        }
    }
}
