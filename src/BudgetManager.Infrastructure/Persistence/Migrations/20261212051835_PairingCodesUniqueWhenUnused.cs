using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PairingCodesUniqueWhenUnused : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_pairing_codes_code_hash",
                table: "pairing_codes");

            migrationBuilder.CreateIndex(
                name: "ix_pairing_codes_code_hash",
                table: "pairing_codes",
                column: "code_hash",
                unique: true,
                filter: "used_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back recreates an unconditional unique index. If two codes ever share a hash (only
            // possible for used codes after Up), the CREATE fails and the rollback stops with nothing lost;
            // delete the duplicate used rows (history only) first. With random 40-bit codes this is very unlikely.
            migrationBuilder.DropIndex(
                name: "ix_pairing_codes_code_hash",
                table: "pairing_codes");

            migrationBuilder.CreateIndex(
                name: "ix_pairing_codes_code_hash",
                table: "pairing_codes",
                column: "code_hash",
                unique: true);
        }
    }
}
