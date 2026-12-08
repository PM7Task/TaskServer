using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssessmentResponses : Migration
    {
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] ReviewKey = ["organization_id", "assignment_id"];
        private static readonly string[] ReviewerKey = ["organization_id", "reviewer_membership_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "submitted_at",
                table: "assessment_assignments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_assessment_assignments_organization_id_id",
                table: "assessment_assignments",
                columns: TenantKey);

            migrationBuilder.CreateTable(
                name: "assessment_answers",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assignment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    question_id = table.Column<Guid>(type: "uuid", nullable: false),
                    text = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                    option_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assessment_answers", x => new { x.organization_id, x.assignment_id, x.question_id });
                    table.CheckConstraint("ck_assessment_answer_value", "(text IS NOT NULL AND btrim(text) <> '' AND cardinality(option_ids) = 0)\nOR (text IS NULL AND cardinality(option_ids) BETWEEN 1 AND 12)");
                    table.ForeignKey(
                        name: "FK_assessment_answers_assessment_assignments_organization_id_a~",
                        columns: x => new { x.organization_id, x.assignment_id },
                        principalTable: "assessment_assignments",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "assessment_reviews",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assignment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reviewer_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assessment_reviews", x => new { x.organization_id, x.assignment_id });
                    table.CheckConstraint("ck_assessment_review_comment", "btrim(comment) <> ''");
                    table.ForeignKey(
                        name: "FK_assessment_reviews_assessment_assignments_organization_id_a~",
                        columns: x => new { x.organization_id, x.assignment_id },
                        principalTable: "assessment_assignments",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_assessment_reviews_memberships_organization_id_reviewer_mem~",
                        columns: x => new { x.organization_id, x.reviewer_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "assessment_scores",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assignment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    criterion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    score = table.Column<int>(type: "integer", nullable: false),
                    max_score = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assessment_scores", x => new { x.organization_id, x.assignment_id, x.criterion_id });
                    table.CheckConstraint("ck_assessment_score_range", "max_score BETWEEN 1 AND 100 AND score BETWEEN 0 AND max_score");
                    table.ForeignKey(
                        name: "FK_assessment_scores_assessment_reviews_organization_id_assign~",
                        columns: x => new { x.organization_id, x.assignment_id },
                        principalTable: "assessment_reviews",
                        principalColumns: ReviewKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_assessment_assignment_submission",
                table: "assessment_assignments",
                sql: "(status IN ('Submitted', 'Reviewed') AND submitted_at IS NOT NULL AND assigned_at <= submitted_at AND submitted_at < due_at)\nOR (status NOT IN ('Submitted', 'Reviewed') AND submitted_at IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_assessment_reviews_organization_id_reviewer_membership_id",
                table: "assessment_reviews",
                columns: ReviewerKey);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM assessment_assignments WHERE submitted_at IS NOT NULL) THEN
                        RAISE EXCEPTION 'Cannot remove assessment responses while submission history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "assessment_answers");

            migrationBuilder.DropTable(
                name: "assessment_scores");

            migrationBuilder.DropTable(
                name: "assessment_reviews");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_assessment_assignments_organization_id_id",
                table: "assessment_assignments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_assessment_assignment_submission",
                table: "assessment_assignments");

            migrationBuilder.DropColumn(
                name: "submitted_at",
                table: "assessment_assignments");
        }
    }
}
