using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InterviewLifecycle : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "interview_activity",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    interview_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    previous_start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    previous_end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_interview_activity", x => new { x.organization_id, x.interview_id, x.version });
                    table.CheckConstraint("ck_interview_activity_version", "version >= 2");
                    table.ForeignKey(
                        name: "FK_interview_activity_AspNetUsers_user_id",
                        column: x => x.user_id,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_interview_activity_interviews_organization_id_interview_id",
                        columns: x => new { x.organization_id, x.interview_id },
                        principalTable: "interviews",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_interview_activity_user_id",
                table: "interview_activity",
                column: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM interview_activity) THEN
                        RAISE EXCEPTION 'Cannot remove interview lifecycle while interview activity exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "interview_activity");
        }
    }
}
