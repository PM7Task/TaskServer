using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CandidateImportIdempotency : Migration
    {
        private static readonly string[] ImportAwareKey = ["organization_id", "actor_id", "route", "key"];
        private static readonly string[] PreviousKey = ["organization_id", "actor_id", "key"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_application_submissions",
                table: "application_submissions");

            migrationBuilder.AddColumn<string>(
                name: "route",
                table: "application_submissions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Apply");

            migrationBuilder.Sql("ALTER TABLE application_submissions ALTER COLUMN route DROP DEFAULT");

            migrationBuilder.AddPrimaryKey(
                name: "PK_application_submissions",
                table: "application_submissions",
                columns: ImportAwareKey);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM application_submissions WHERE route <> 'Apply') THEN
                        RAISE EXCEPTION 'Cannot downgrade while candidate import receipts exist';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropPrimaryKey(
                name: "PK_application_submissions",
                table: "application_submissions");

            migrationBuilder.DropColumn(
                name: "route",
                table: "application_submissions");

            migrationBuilder.AddPrimaryKey(
                name: "PK_application_submissions",
                table: "application_submissions",
                columns: PreviousKey);
        }
    }
}
