using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PairingAuditLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "created_by_device_id",
                table: "pairing_codes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "pairing_code_id",
                table: "devices",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_pairing_codes_created_by_device_id",
                table: "pairing_codes",
                column: "created_by_device_id");

            migrationBuilder.CreateIndex(
                name: "ix_devices_pairing_code_id",
                table: "devices",
                column: "pairing_code_id");

            migrationBuilder.AddForeignKey(
                name: "fk_devices_pairing_codes_pairing_code_id",
                table: "devices",
                column: "pairing_code_id",
                principalTable: "pairing_codes",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_pairing_codes_devices_created_by_device_id",
                table: "pairing_codes",
                column: "created_by_device_id",
                principalTable: "devices",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_devices_pairing_codes_pairing_code_id",
                table: "devices");

            migrationBuilder.DropForeignKey(
                name: "fk_pairing_codes_devices_created_by_device_id",
                table: "pairing_codes");

            migrationBuilder.DropIndex(
                name: "ix_pairing_codes_created_by_device_id",
                table: "pairing_codes");

            migrationBuilder.DropIndex(
                name: "ix_devices_pairing_code_id",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "created_by_device_id",
                table: "pairing_codes");

            migrationBuilder.DropColumn(
                name: "pairing_code_id",
                table: "devices");
        }
    }
}
