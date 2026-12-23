using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MemberColors : Migration
    {
        // The palette as it was when colours came in (MemberColors.Palette), written here so this migration does the same
        // thing whatever the palette becomes later.
        private const string Palette = "'#5BD46A', '#B69CFF', '#7FB2FF', '#F5C451', '#FF9F6B', '#6FD6A8', '#FF7FA8', '#9CC3FF'";

        /// <inheritdoc />
        /// <remarks>
        /// Existing members take the palette in the family's order: the active ones by name, then the deactivated ones
        /// (their past entries still show them), and the palette starts again after the 8th. Each member can change
        /// theirs afterwards.
        /// </remarks>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "color",
                table: "members",
                type: "character varying(7)",
                maxLength: 7,
                nullable: false,
                defaultValue: "#5BD46A");

            migrationBuilder.Sql($"""
                UPDATE members AS m
                SET color = (ARRAY[{Palette}])[((ordered.n - 1) % 8) + 1]
                FROM (SELECT id, row_number() OVER (ORDER BY deactivated_at IS NOT NULL, display_name, id) AS n
                      FROM members) AS ordered
                WHERE m.id = ordered.id;
                ALTER TABLE members ALTER COLUMN color DROP DEFAULT;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_members_color",
                table: "members",
                sql: "color ~ '^#[0-9A-F]{6}$'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_members_color",
                table: "members");

            migrationBuilder.DropColumn(
                name: "color",
                table: "members");
        }
    }
}
