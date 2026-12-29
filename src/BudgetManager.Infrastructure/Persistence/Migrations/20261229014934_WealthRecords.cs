using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WealthRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_accounts_kind",
                table: "accounts");

            migrationBuilder.AddColumn<decimal>(
                name: "fixed_monthly_contribution",
                table: "accounts",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "follows_return",
                table: "accounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "account_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_on = table.Column<DateOnly>(type: "date", nullable: false),
                    value_before = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    contribution = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account_entries", x => x.id);
                    table.CheckConstraint("ck_account_entries_value_after", "value_before + contribution >= 0");
                    table.CheckConstraint("ck_account_entries_value_before", "value_before >= 0");
                    table.ForeignKey(
                        name: "fk_account_entries_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_account_entries_members_created_by",
                        column: x => x.created_by,
                        principalTable: "members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_accounts_fixed_monthly_contribution",
                table: "accounts",
                sql: "fixed_monthly_contribution > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_accounts_kind",
                table: "accounts",
                sql: "kind IN ('bank', 'credit_card', 'cash', 'investment', 'pension', 'savings', 'asset', 'debt')");

            migrationBuilder.CreateIndex(
                name: "ix_account_entries_account_id_recorded_on",
                table: "account_entries",
                columns: new[] { "account_id", "recorded_on" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_account_entries_created_by",
                table: "account_entries",
                column: "created_by");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back fails once an account is a savings fund, an asset or a debt: the old kinds have no faithful
            // place for them, so the check refuses them rather than relabel them (and the records go with the table).
            migrationBuilder.DropTable(
                name: "account_entries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_accounts_fixed_monthly_contribution",
                table: "accounts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_accounts_kind",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "fixed_monthly_contribution",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "follows_return",
                table: "accounts");

            migrationBuilder.AddCheckConstraint(
                name: "ck_accounts_kind",
                table: "accounts",
                sql: "kind IN ('bank', 'credit_card', 'cash', 'investment', 'pension')");
        }
    }
}
