using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartHire.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OfferRevisionAndWithdrawal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "withdrawal_reason",
                table: "offers",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_offer_withdrawal",
                table: "offers",
                sql: "(status = 'Withdrawn' AND withdrawal_reason IS NOT NULL AND btrim(withdrawal_reason) <> '')\nOR (status <> 'Withdrawn' AND withdrawal_reason IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM offers WHERE withdrawal_reason IS NOT NULL) THEN
                        RAISE EXCEPTION 'Cannot remove offer withdrawal reasons while withdrawal history exists.';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_offer_withdrawal",
                table: "offers");

            migrationBuilder.DropColumn(
                name: "withdrawal_reason",
                table: "offers");
        }
    }
}
