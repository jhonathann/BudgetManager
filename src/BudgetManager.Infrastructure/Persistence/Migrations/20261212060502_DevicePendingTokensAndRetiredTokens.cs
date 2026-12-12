using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DevicePendingTokensAndRetiredTokens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Hand-written. EF proposed renaming previous_token_hash to pending_token_hash, which would make every
            // device's old token valid again. Old tokens must become retired, never pending.

            // 1. Retired tokens: every replaced token, so any of them coming back revokes its device.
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

            // 2. The old design's previous tokens are retired tokens.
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

            // 3. Pending tokens start empty: each device's next sign-in issues one.
            migrationBuilder.AddColumn<byte[]>(
                name: "pending_token_hash",
                table: "devices",
                type: "bytea",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_devices_pending_token_hash",
                table: "devices",
                column: "pending_token_hash",
                unique: true);

            // 4. Why a device was revoked. Devices revoked before this existed were revoked by hand.
            migrationBuilder.AddColumn<string>(
                name: "revoked_reason",
                table: "devices",
                type: "text",
                nullable: true);

            migrationBuilder.Sql("UPDATE devices SET revoked_reason = 'admin' WHERE revoked_at IS NOT NULL;");

            migrationBuilder.AddCheckConstraint(
                name: "ck_devices_revoked_reason",
                table: "devices",
                sql: "revoked_reason IN ('token_reuse', 'admin')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_devices_revoked_reason_set",
                table: "devices",
                sql: "(revoked_at IS NULL) = (revoked_reason IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Back to one current and one remembered previous token per device. A client keeps only the newest
            // token it received, which is the pending one when it exists, so that becomes current (its old current
            // becomes "previous"). Devices without a pending token keep their current token, and their most recently
            // retired token becomes "previous". A device whose last sign-in response was lost would have to re-pair.
            migrationBuilder.AddColumn<byte[]>(
                name: "previous_token_hash",
                table: "devices",
                type: "bytea",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE devices SET previous_token_hash = token_hash, token_hash = pending_token_hash
                WHERE pending_token_hash IS NOT NULL;

                UPDATE devices SET previous_token_hash = latest.token_hash
                FROM (SELECT DISTINCT ON (device_id) device_id, token_hash
                      FROM device_retired_tokens ORDER BY device_id, retired_at DESC) AS latest
                WHERE devices.id = latest.device_id AND devices.previous_token_hash IS NULL;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_devices_revoked_reason_set",
                table: "devices");

            migrationBuilder.DropCheckConstraint(
                name: "ck_devices_revoked_reason",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "revoked_reason",
                table: "devices");

            migrationBuilder.DropIndex(
                name: "ix_devices_pending_token_hash",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "pending_token_hash",
                table: "devices");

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
