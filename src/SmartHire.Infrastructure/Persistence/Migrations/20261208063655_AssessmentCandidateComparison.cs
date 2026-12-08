using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssessmentCandidateComparison : Migration
    {
        private static readonly string[] ComparisonKey = ["organization_id", "application_id", "template_id", "template_version", "assigned_at", "id"];
        private static readonly bool[] SortDescending = [false, false, false, false, true, true];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_assessment_assignments_comparison",
                table: "assessment_assignments",
                columns: ComparisonKey,
                descending: SortDescending);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_assessment_assignments_comparison",
                table: "assessment_assignments");
        }
    }
}
