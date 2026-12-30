using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RubroAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "account_id",
                table: "rubros",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_rubros_account_id",
                table: "rubros",
                column: "account_id");

            migrationBuilder.AddForeignKey(
                name: "fk_rubros_accounts_account_id",
                table: "rubros",
                column: "account_id",
                principalTable: "accounts",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_rubros_accounts_account_id",
                table: "rubros");

            migrationBuilder.DropIndex(
                name: "ix_rubros_account_id",
                table: "rubros");

            migrationBuilder.DropColumn(
                name: "account_id",
                table: "rubros");
        }
    }
}
