using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SplitCalculations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "split_calculations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    calculated_by = table.Column<Guid>(type: "uuid", nullable: false),
                    calculated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_split_calculations", x => x.id);
                    table.CheckConstraint("ck_split_calculations_month", "EXTRACT(DAY FROM month) = 1");
                    table.ForeignKey(
                        name: "fk_split_calculations_members_calculated_by",
                        column: x => x.calculated_by,
                        principalTable: "members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "split_parts",
                columns: table => new
                {
                    calculation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_split_parts", x => new { x.calculation_id, x.account_id });
                    table.CheckConstraint("ck_split_parts_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_split_parts_accounts_account_id",
                        column: x => x.account_id,
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_split_parts_split_calculations_calculation_id",
                        column: x => x.calculation_id,
                        principalTable: "split_calculations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_split_calculations_calculated_by",
                table: "split_calculations",
                column: "calculated_by");

            migrationBuilder.CreateIndex(
                name: "ix_split_calculations_month",
                table: "split_calculations",
                column: "month");

            migrationBuilder.CreateIndex(
                name: "ix_split_parts_account_id",
                table: "split_parts",
                column: "account_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "split_parts");

            migrationBuilder.DropTable(
                name: "split_calculations");
        }
    }
}
