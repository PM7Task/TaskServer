using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InterviewQuestionPlans : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] AuthorKey = ["organization_id", "author_membership_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "interview_question_plans",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    interview_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    author_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content = table.Column<string>(type: "jsonb", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_interview_question_plans", x => new { x.organization_id, x.interview_id, x.version });
                    table.CheckConstraint("ck_interview_question_plan_version", "version >= 2");
                    table.ForeignKey(
                        name: "FK_interview_question_plans_interviews_organization_id_intervi~",
                        columns: x => new { x.organization_id, x.interview_id },
                        principalTable: "interviews",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_interview_question_plans_memberships_organization_id_author~",
                        columns: x => new { x.organization_id, x.author_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_interview_question_plans_organization_id_author_membership_~",
                table: "interview_question_plans",
                columns: AuthorKey);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM interview_question_plans) THEN
                        RAISE EXCEPTION 'Cannot remove interview plans while plan history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "interview_question_plans");
        }
    }
}
