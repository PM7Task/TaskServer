using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InterviewEvaluations : Migration
    {
        private static readonly string[] PlanKey = ["organization_id", "interview_id", "version"];
        private static readonly string[] TenantKey = ["organization_id", "id"];
        private static readonly string[] RoundKey = ["organization_id", "interview_id"];
        private static readonly string[] RevisionAuthorKey = ["organization_id", "author_membership_id"];
        private static readonly string[] RoundCloserKey = ["organization_id", "closed_by_membership_id"];
        private static readonly string[] RoundPlanKey = ["organization_id", "interview_id", "plan_version"];
        private static readonly string[] EvaluatorKey = ["organization_id", "evaluator_membership_id"];
        private static readonly string[] InterviewEvaluatorKey = ["organization_id", "interview_id", "evaluator_membership_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "evaluation_rounds",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    interview_id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_version = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    decision = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    override_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    missing_evaluator_membership_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_by_membership_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evaluation_rounds", x => new { x.organization_id, x.interview_id });
                    table.CheckConstraint("ck_evaluation_round_state", "(version = 1 AND num_nonnulls(closed_at, closed_by_membership_id, decision, reason, override_reason) = 0\n    AND cardinality(missing_evaluator_membership_ids) = 0)\nOR (version = 2 AND num_nonnulls(closed_at, closed_by_membership_id, decision, reason) = 4 AND btrim(reason) <> ''\n    AND ((cardinality(missing_evaluator_membership_ids) = 0 AND override_reason IS NULL)\n        OR (cardinality(missing_evaluator_membership_ids) > 0 AND override_reason IS NOT NULL AND btrim(override_reason) <> '')))");
                    table.ForeignKey(
                        name: "FK_evaluation_rounds_interview_question_plans_organization_id_~",
                        columns: x => new { x.organization_id, x.interview_id, x.plan_version },
                        principalTable: "interview_question_plans",
                        principalColumns: PlanKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_evaluation_rounds_memberships_organization_id_closed_by_mem~",
                        columns: x => new { x.organization_id, x.closed_by_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "interview_evaluations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    interview_id = table.Column<Guid>(type: "uuid", nullable: false),
                    evaluator_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_interview_evaluations", x => x.id);
                    table.UniqueConstraint("AK_interview_evaluations_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_interview_evaluation_submission", "(status = 'Draft' AND submitted_at IS NULL)\nOR (status IN ('Submitted', 'Locked') AND submitted_at IS NOT NULL AND submitted_at >= created_at\n    AND comment IS NOT NULL AND btrim(comment) <> '')");
                    table.CheckConstraint("ck_interview_evaluation_version", "version >= 1");
                    table.ForeignKey(
                        name: "FK_interview_evaluations_evaluation_rounds_organization_id_int~",
                        columns: x => new { x.organization_id, x.interview_id },
                        principalTable: "evaluation_rounds",
                        principalColumns: RoundKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_interview_evaluations_memberships_organization_id_evaluator~",
                        columns: x => new { x.organization_id, x.evaluator_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "evaluation_revisions",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    evaluation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    previous_version = table.Column<int>(type: "integer", nullable: false),
                    author_membership_id = table.Column<Guid>(type: "uuid", nullable: false),
                    previous_content = table.Column<string>(type: "jsonb", nullable: false),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evaluation_revisions", x => new { x.organization_id, x.evaluation_id, x.previous_version });
                    table.CheckConstraint("ck_evaluation_revision", "previous_version > 1 AND btrim(reason) <> ''");
                    table.ForeignKey(
                        name: "FK_evaluation_revisions_interview_evaluations_organization_id_~",
                        columns: x => new { x.organization_id, x.evaluation_id },
                        principalTable: "interview_evaluations",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_evaluation_revisions_memberships_organization_id_author_mem~",
                        columns: x => new { x.organization_id, x.author_membership_id },
                        principalTable: "memberships",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "evaluation_scores",
                columns: table => new
                {
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    evaluation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    criterion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    score = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evaluation_scores", x => new { x.organization_id, x.evaluation_id, x.criterion_id });
                    table.CheckConstraint("ck_evaluation_score_range", "score BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_evaluation_scores_interview_evaluations_organization_id_eva~",
                        columns: x => new { x.organization_id, x.evaluation_id },
                        principalTable: "interview_evaluations",
                        principalColumns: TenantKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_revisions_organization_id_author_membership_id",
                table: "evaluation_revisions",
                columns: RevisionAuthorKey);

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_rounds_organization_id_closed_by_membership_id",
                table: "evaluation_rounds",
                columns: RoundCloserKey);

            migrationBuilder.CreateIndex(
                name: "IX_evaluation_rounds_organization_id_interview_id_plan_version",
                table: "evaluation_rounds",
                columns: RoundPlanKey);

            migrationBuilder.CreateIndex(
                name: "IX_interview_evaluations_organization_id_evaluator_membership_~",
                table: "interview_evaluations",
                columns: EvaluatorKey);

            migrationBuilder.CreateIndex(
                name: "IX_interview_evaluations_organization_id_interview_id_evaluato~",
                table: "interview_evaluations",
                columns: InterviewEvaluatorKey,
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM evaluation_rounds) THEN
                        RAISE EXCEPTION 'Cannot remove interview evaluations while evaluation round history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "evaluation_revisions");

            migrationBuilder.DropTable(
                name: "evaluation_scores");

            migrationBuilder.DropTable(
                name: "interview_evaluations");

            migrationBuilder.DropTable(
                name: "evaluation_rounds");
        }
    }
}
