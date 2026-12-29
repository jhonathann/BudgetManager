using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace BudgetManager.Infrastructure.Tests.Persistence;

public class MigrationTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrations_match_the_current_model()
    {
        // Fails when an entity or configuration changed without a new migration (`dotnet ef migrations add`).
        await using var db = postgres.CreateContext();

        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Migrations_roll_back_completely_and_apply_again()
    {
        // A separate database, so rolling back doesn't disturb the tests sharing the main one.
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"rollback_{Guid.NewGuid():N}" };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));
        var migrator = db.GetService<IMigrator>();

        await db.Database.MigrateAsync(Ct);
        await migrator.MigrateAsync(Migration.InitialDatabase, cancellationToken: Ct); // every Down()
        var tablesAfterRollback = await CountTablesAsync(db);
        await db.Database.MigrateAsync(Ct); // every Up() again

        Assert.Equal(0, tablesAfterRollback);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
        Assert.Equal(db.Model.GetEntityTypes().Select(e => e.GetTableName()).Distinct().Count(), await CountTablesAsync(db));
    }

    [Fact]
    public async Task Existing_categories_take_the_palette_in_the_family_s_order_and_none_is_a_savings_one()
    {
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"data_{Guid.NewGuid():N}" };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("CaseInsensitiveTreeNames", cancellationToken: Ct);
        // 16 active categories, added out of order, and one archived (made up): the 15th starts the palette again. Two
        // share a position (two adds at once), and the one first by name comes first, as on the screen, though added last.
        await db.Database.ExecuteSqlAsync($"INSERT INTO categories (id, name, sort_order) VALUES ({Guid.CreateVersion7()}, 'Zeta', 14)", Ct);
        var orders = new[] { 3, 0, 14, 1, 2, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 };
        foreach (var order in orders)
        {
            await db.Database.ExecuteSqlAsync($"INSERT INTO categories (id, name, sort_order) VALUES ({Guid.CreateVersion7()}, {"Categoría " + order}, {order})", Ct);
        }

        await db.Database.ExecuteSqlAsync($"INSERT INTO categories (id, name, sort_order, archived_at) VALUES ({Guid.CreateVersion7()}, 'Archivada', 0, now())", Ct);

        await migrator.MigrateAsync(cancellationToken: Ct);

        var colors = await db.Categories.AsNoTracking().OrderBy(c => c.ArchivedAt != null).ThenBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new { c.Name, c.Color, c.Kind }).ToListAsync(Ct);
        string[] palette = // as on 2026-12-21, like the migration's own copy: a later change to the palette doesn't move it
        [
            "#5BD46A", "#8FA3B8", "#A6EBAE", "#7FB2FF", "#F49AC1", "#5FD4D0", "#B69CFF",
            "#F5C451", "#FF9F6B", "#E8E27A", "#6FD6A8", "#9CC3FF", "#E6A6FF", "#FF7FA8",
        ];
        Assert.Equal(
            [.. palette.Select((color, order) => ("Categoría " + order, color)), ("Categoría 14", palette[0]), ("Zeta", palette[1]), ("Archivada", palette[2])],
            colors.Select(c => (c.Name, c.Color))); // the archived one last
        Assert.All(colors, c => Assert.Equal(CategoryKind.Spending, c.Kind)); // none was a savings one
        Assert.Null(await ColumnDefaultAsync(db, "categories", "color")); // only for the rows there: a new one is given its colour

        await migrator.MigrateAsync("CaseInsensitiveTreeNames", cancellationToken: Ct);

        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM information_schema.columns WHERE table_name = 'categories' AND column_name IN ('color', 'is_savings', 'kind')").SingleAsync(Ct));
    }

    [Fact]
    public async Task A_savings_category_becomes_of_the_savings_kind_and_the_rest_del_mes_and_back()
    {
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"data_{Guid.NewGuid():N}" };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("CategoryColorAndSavings", cancellationToken: Ct);
        await db.Database.ExecuteSqlAsync($"INSERT INTO categories (id, name, sort_order, color, is_savings) VALUES ({Guid.CreateVersion7()}, 'Ahorros', 0, '#5BD46A', true)", Ct);
        await db.Database.ExecuteSqlAsync($"INSERT INTO categories (id, name, sort_order, color) VALUES ({Guid.CreateVersion7()}, 'Comida', 1, '#8FA3B8')", Ct);

        await migrator.MigrateAsync(cancellationToken: Ct);

        Assert.Equal([("Ahorros", CategoryKind.Savings), ("Comida", CategoryKind.Spending)],
            (await db.Categories.AsNoTracking().OrderBy(c => c.SortOrder).ToListAsync(Ct)).Select(c => (c.Name, c.Kind)));
        await db.Database.ExecuteSqlAsync($"UPDATE categories SET kind = 'fund' WHERE name = 'Comida'", Ct);

        await migrator.MigrateAsync("CategoryColorAndSavings", cancellationToken: Ct);

        Assert.Equal([true, false], await db.Database.SqlQuery<bool>($"SELECT is_savings AS \"Value\" FROM categories ORDER BY sort_order").ToListAsync(Ct)); // a fund can't be said: ordinary
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM information_schema.columns WHERE table_name = 'categories' AND column_name = 'kind'").SingleAsync(Ct));
    }

    [Fact]
    public async Task Existing_accounts_are_kept_not_followed_and_without_a_fixed_contribution()
    {
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"data_{Guid.NewGuid():N}" };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("MemberColors", cancellationToken: Ct);
        await db.Database.ExecuteSqlAsync($"INSERT INTO accounts (id, name, kind) VALUES ({Guid.CreateVersion7()}, 'Tarjeta', 'credit_card')", Ct);

        await migrator.MigrateAsync(cancellationToken: Ct);

        var account = await db.Accounts.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(("Tarjeta", AccountKind.CreditCard, false, (decimal?)null), (account.Name, account.Kind, account.FollowsReturn, account.FixedMonthlyContribution));
    }

    [Fact]
    public async Task Existing_members_take_the_palette_in_the_family_s_order()
    {
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"data_{Guid.NewGuid():N}" };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("CategoryKinds", cancellationToken: Ct);
        // Nine active members, added out of name order, and one deactivated (made up): the 9th starts the palette again.
        foreach (var name in new[] { "Inés", "Ana", "Hugo", "Beto", "Gabi", "Caro", "Fabio", "Dani", "Eva" })
        {
            await db.Database.ExecuteSqlAsync($"INSERT INTO members (id, display_name, role) VALUES ({Guid.CreateVersion7()}, {name}, 'member')", Ct);
        }

        await db.Database.ExecuteSqlAsync($"INSERT INTO members (id, display_name, role, deactivated_at) VALUES ({Guid.CreateVersion7()}, 'Abel', 'member', now())", Ct);

        await migrator.MigrateAsync(cancellationToken: Ct);

        string[] palette = ["#5BD46A", "#B69CFF", "#7FB2FF", "#F5C451", "#FF9F6B", "#6FD6A8", "#FF7FA8", "#9CC3FF"]; // as on 2026-12-22
        Assert.Equal(
            [("Ana", palette[0]), ("Beto", palette[1]), ("Caro", palette[2]), ("Dani", palette[3]), ("Eva", palette[4]),
             ("Fabio", palette[5]), ("Gabi", palette[6]), ("Hugo", palette[7]), ("Inés", palette[0]), ("Abel", palette[1])], // the deactivated one last
            (await db.Members.AsNoTracking().OrderBy(m => m.DeactivatedAt != null).ThenBy(m => m.DisplayName).ToListAsync(Ct)).Select(m => (m.DisplayName, m.Color)));
        Assert.Null(await ColumnDefaultAsync(db, "members", "color")); // only for the rows there: a new one is given its colour

        await migrator.MigrateAsync("CategoryKinds", cancellationToken: Ct);

        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM information_schema.columns WHERE table_name = 'members' AND column_name = 'color'").SingleAsync(Ct));
    }

    private static async Task<string?> ColumnDefaultAsync(BudgetDbContext db, string table, string column) =>
        await db.Database.SqlQuery<string?>($"SELECT column_default AS \"Value\" FROM information_schema.columns WHERE table_name = {table} AND column_name = {column}").SingleAsync(Ct);

    [Fact]
    public async Task Moving_to_pending_tokens_keeps_old_tokens_retired_never_valid()
    {
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"data_{Guid.NewGuid():N}" };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("PairingCodesUniqueWhenUnused", cancellationToken: Ct);

        // Old schema: one remembered previous token per device. One device was revoked by hand.
        var member = Guid.CreateVersion7();
        var active = Guid.CreateVersion7();
        var revoked = Guid.CreateVersion7();
        var rotatedAt = new DateTimeOffset(2026, 2, 1, 8, 0, 0, TimeSpan.Zero);
        byte[] activeCurrent = [1], activePrevious = [2], revokedCurrent = [3], revokedPrevious = [4];
        await db.Database.ExecuteSqlAsync($"INSERT INTO members (id, display_name, role) VALUES ({member}, 'Migrated member', 'member')", Ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO devices (id, member_id, name, platform, token_hash, previous_token_hash, token_rotated_at, revoked_at)
            VALUES ({active}, {member}, 'Phone', 'android', {activeCurrent}, {activePrevious}, {rotatedAt}, NULL),
                   ({revoked}, {member}, 'Old laptop', 'web', {revokedCurrent}, {revokedPrevious}, {rotatedAt}, {rotatedAt})
            """, Ct);

        await migrator.MigrateAsync(cancellationToken: Ct);

        var retired = await db.RetiredDeviceTokens.AsNoTracking().OrderBy(t => t.TokenHash).ToListAsync(Ct);
        Assert.Equal([activePrevious, revokedPrevious], retired.Select(t => t.TokenHash));
        Assert.All(retired, t => Assert.Equal(rotatedAt, t.RetiredAt));
        var devices = await db.Devices.AsNoTracking().ToDictionaryAsync(d => d.Id, Ct);
        Assert.Null(devices[active].PendingTokenHash);          // the old previous token did not become valid
        Assert.Equal(activeCurrent, devices[active].TokenHash);
        Assert.Null(devices[active].RevokedReason);
        Assert.Equal(RevocationReason.Admin, devices[revoked].RevokedReason);

        // Back down. A device with a pending token: its app holds the pending one, so that becomes current.
        // A device without one keeps its current token, and its most recently retired token becomes "previous".
        byte[] pending = [6], newerRetired = [5];
        await db.Database.ExecuteSqlAsync($"UPDATE devices SET pending_token_hash = {pending} WHERE id = {active}", Ct);
        await db.Database.ExecuteSqlAsync($"INSERT INTO device_retired_tokens (token_hash, device_id, retired_at) VALUES ({newerRetired}, {revoked}, {rotatedAt.AddDays(1)})", Ct);
        await migrator.MigrateAsync("PairingCodesUniqueWhenUnused", cancellationToken: Ct);

        var (activeNow, activePrevious2) = await TokensAsync(db, active);
        Assert.Equal(pending, activeNow);
        Assert.Equal(activeCurrent, activePrevious2);
        var (revokedNow, revokedPrevious2) = await TokensAsync(db, revoked);
        Assert.Equal(revokedCurrent, revokedNow);
        Assert.Equal(newerRetired, revokedPrevious2);
    }

    [Fact]
    public async Task Rolling_back_idle_revocations_keeps_those_devices_revoked()
    {
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"data_{Guid.NewGuid():N}" };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(cancellationToken: Ct);
        var member = Guid.CreateVersion7();
        var idle = Guid.CreateVersion7();
        var reused = Guid.CreateVersion7();
        var revokedAt = new DateTimeOffset(2026, 5, 1, 8, 0, 0, TimeSpan.Zero);
        await db.Database.ExecuteSqlAsync($"INSERT INTO members (id, display_name, role, color) VALUES ({member}, 'Migrated member', 'member', '#5BD46A')", Ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO devices (id, member_id, name, platform, token_hash, token_rotated_at, revoked_at, revoked_reason)
            VALUES ({idle}, {member}, 'Lost phone', 'android', {new byte[] { 1 }}, {revokedAt}, {revokedAt}, 'idle'),
                   ({reused}, {member}, 'Copied', 'web', {new byte[] { 2 }}, {revokedAt}, {revokedAt}, 'token_reuse')
            """, Ct);

        await migrator.MigrateAsync("PairingAuditLinks", cancellationToken: Ct); // the migration before idle revocation

        var devices = await db.Database.SqlQuery<ReasonRow>($"SELECT id, revoked_at, revoked_reason FROM devices").ToDictionaryAsync(d => d.Id, Ct);
        Assert.Equal((revokedAt, "admin"), (devices[idle].RevokedAt!.Value, devices[idle].RevokedReason!)); // still revoked
        Assert.Equal("token_reuse", devices[reused].RevokedReason);
    }

    [Fact]
    public async Task Rolling_back_sign_out_revocations_keeps_those_devices_revoked()
    {
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = $"data_{Guid.NewGuid():N}" };
        await using var db = new BudgetDbContext(BudgetDatabase.CreateOptions(connection.ConnectionString));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(cancellationToken: Ct);
        var member = Guid.CreateVersion7();
        var signedOut = Guid.CreateVersion7();
        var idle = Guid.CreateVersion7();
        var revokedAt = new DateTimeOffset(2026, 5, 1, 8, 0, 0, TimeSpan.Zero);
        await db.Database.ExecuteSqlAsync($"INSERT INTO members (id, display_name, role, color) VALUES ({member}, 'Migrated member', 'member', '#5BD46A')", Ct);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO devices (id, member_id, name, platform, token_hash, token_rotated_at, revoked_at, revoked_reason)
            VALUES ({signedOut}, {member}, 'Shared laptop', 'web', {new byte[] { 1 }}, {revokedAt}, {revokedAt}, 'signed_out'),
                   ({idle}, {member}, 'Lost phone', 'android', {new byte[] { 2 }}, {revokedAt}, {revokedAt}, 'idle')
            """, Ct);

        await migrator.MigrateAsync("DeviceIdleRevocation", cancellationToken: Ct); // the migration before sign-out

        var devices = await db.Database.SqlQuery<ReasonRow>($"SELECT id, revoked_at, revoked_reason FROM devices").ToDictionaryAsync(d => d.Id, Ct);
        Assert.Equal((revokedAt, "admin"), (devices[signedOut].RevokedAt!.Value, devices[signedOut].RevokedReason!)); // still revoked
        Assert.Equal("idle", devices[idle].RevokedReason);
    }

    private sealed class ReasonRow
    {
        public Guid Id { get; set; }

        public DateTimeOffset? RevokedAt { get; set; }

        public string? RevokedReason { get; set; }
    }

    private static async Task<(byte[] Current, byte[]? Previous)> TokensAsync(BudgetDbContext db, Guid deviceId)
    {
        var current = await db.Database.SqlQuery<byte[]>($"SELECT token_hash AS \"Value\" FROM devices WHERE id = {deviceId}").SingleAsync(Ct);
        var previous = await db.Database.SqlQuery<byte[]>($"SELECT previous_token_hash AS \"Value\" FROM devices WHERE id = {deviceId}").SingleAsync(Ct);
        return (current, previous);
    }

    /// <summary>Application tables, excluding EF's migration history table.</summary>
    private static Task<int> CountTablesAsync(BudgetDbContext db) =>
        db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public' AND table_name <> '__EFMigrationsHistory'")
            .SingleAsync(Ct);
}
