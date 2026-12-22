using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CategoryKinds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A category's kind replaces the savings flag (#91): savings ones stay savings, every other one starts
            // «Del mes» (spending); an admin marks funds afterwards.
            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "categories",
                type: "text",
                nullable: false,
                defaultValue: "spending");

            migrationBuilder.Sql("UPDATE categories SET kind = 'savings' WHERE is_savings;");

            migrationBuilder.DropColumn(
                name: "is_savings",
                table: "categories");

            migrationBuilder.AddCheckConstraint(
                name: "ck_categories_kind",
                table: "categories",
                sql: "kind IN ('spending', 'fund', 'savings')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Back to the flag: savings ones keep it; a fund becomes an ordinary category (the flag can't say fund).
            migrationBuilder.AddColumn<bool>(
                name: "is_savings",
                table: "categories",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql("UPDATE categories SET is_savings = true WHERE kind = 'savings';");

            migrationBuilder.DropCheckConstraint(
                name: "ck_categories_kind",
                table: "categories");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "categories");
        }
    }
}
