using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeviceTokenFamilies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Order matters: create the new table and copy the remembered previous tokens into it before the
            // old column is dropped, so no device loses its reuse detection.
            migrationBuilder.CreateTable(
                name: "device_retired_tokens",
                columns: table => new
                {
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_device_retired_tokens", x => x.token_hash);
                    table.ForeignKey(
                        name: "fk_device_retired_tokens_devices_device_id",
                        column: x => x.device_id,
                        principalTable: "devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_device_retired_tokens_device_id",
                table: "device_retired_tokens",
                column: "device_id");

            migrationBuilder.Sql("""
                INSERT INTO device_retired_tokens (token_hash, device_id, retired_at)
                SELECT previous_token_hash, id, token_rotated_at FROM devices WHERE previous_token_hash IS NOT NULL;
                """);

            migrationBuilder.DropIndex(
                name: "ix_devices_previous_token_hash",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "previous_token_hash",
                table: "devices");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rolling back keeps only each device's most recently retired token (all the old design could hold).
            migrationBuilder.AddColumn<byte[]>(
                name: "previous_token_hash",
                table: "devices",
                type: "bytea",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE devices SET previous_token_hash = latest.token_hash
                FROM (SELECT DISTINCT ON (device_id) device_id, token_hash
                      FROM device_retired_tokens ORDER BY device_id, retired_at DESC) AS latest
                WHERE devices.id = latest.device_id;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_devices_previous_token_hash",
                table: "devices",
                column: "previous_token_hash",
                unique: true);

            migrationBuilder.DropTable(
                name: "device_retired_tokens");
        }
    }
}
