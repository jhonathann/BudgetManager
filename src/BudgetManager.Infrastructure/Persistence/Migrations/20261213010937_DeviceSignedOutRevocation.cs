using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeviceSignedOutRevocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_devices_revoked_reason",
                table: "devices");

            migrationBuilder.AddCheckConstraint(
                name: "ck_devices_revoked_reason",
                table: "devices",
                sql: "revoked_reason IN ('token_reuse', 'admin', 'idle', 'signed_out')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old constraint doesn't know 'signed_out': those devices stay revoked, as if by an admin.
            migrationBuilder.Sql("UPDATE devices SET revoked_reason = 'admin' WHERE revoked_reason = 'signed_out';");

            migrationBuilder.DropCheckConstraint(
                name: "ck_devices_revoked_reason",
                table: "devices");

            migrationBuilder.AddCheckConstraint(
                name: "ck_devices_revoked_reason",
                table: "devices",
                sql: "revoked_reason IN ('token_reuse', 'admin', 'idle')");
        }
    }
}
