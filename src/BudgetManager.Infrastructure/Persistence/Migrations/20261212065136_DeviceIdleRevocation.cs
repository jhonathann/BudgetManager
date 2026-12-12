using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetManager.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeviceIdleRevocation : Migration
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
                sql: "revoked_reason IN ('token_reuse', 'admin', 'idle')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old constraint doesn't know 'idle': those devices stay revoked, as if by an admin.
            migrationBuilder.Sql("UPDATE devices SET revoked_reason = 'admin' WHERE revoked_reason = 'idle';");

            migrationBuilder.DropCheckConstraint(
                name: "ck_devices_revoked_reason",
                table: "devices");

            migrationBuilder.AddCheckConstraint(
                name: "ck_devices_revoked_reason",
                table: "devices",
                sql: "revoked_reason IN ('token_reuse', 'admin')");
        }
    }
}
