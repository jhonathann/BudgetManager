using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CategoryColorAndSavings : Migration
    {
        // The palette as it was when colours came in (CategoryColors.Palette), written here so this migration does the
        // same thing whatever the palette becomes later.
        private const string Palette =
            "'#5BD46A', '#8FA3B8', '#A6EBAE', '#7FB2FF', '#F49AC1', '#5FD4D0', '#B69CFF', " +
            "'#F5C451', '#FF9F6B', '#E8E27A', '#6FD6A8', '#9CC3FF', '#E6A6FF', '#FF7FA8'";

        /// <inheritdoc />
        /// <remarks>
        /// Existing categories take the palette in the family's order: the active ones by their order, then the archived
        /// ones, and the palette starts again after the 14th. None is a savings category until an admin says so.
        /// </remarks>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "color",
                table: "categories",
                type: "character varying(7)",
                maxLength: 7,
                nullable: false,
                defaultValue: "#5BD46A");

            migrationBuilder.Sql($"""
                UPDATE categories AS c
                SET color = (ARRAY[{Palette}])[((ordered.n - 1) % 14) + 1]
                FROM (SELECT id, row_number() OVER (ORDER BY archived_at IS NOT NULL, sort_order, created_at, id) AS n
                      FROM categories) AS ordered
                WHERE c.id = ordered.id;
                ALTER TABLE categories ALTER COLUMN color DROP DEFAULT;
                """);

            migrationBuilder.AddColumn<bool>(
                name: "is_savings",
                table: "categories",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_categories_color",
                table: "categories",
                sql: "color ~ '^#[0-9A-F]{6}$'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_categories_color",
                table: "categories");

            migrationBuilder.DropColumn(
                name: "color",
                table: "categories");

            migrationBuilder.DropColumn(
                name: "is_savings",
                table: "categories");
        }
    }
}
