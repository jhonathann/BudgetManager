using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Movements;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Tests.Persistence;

/// <summary>Values survive a round trip through PostgreSQL exactly, and are stored in the documented format.</summary>
public class PersistenceTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_movement_round_trips_exactly()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var rubro = TestData.Rubro(db);
        var member = TestData.Member(db);
        var account = new Account { Name = "Debit card", Kind = AccountKind.CreditCard, OwnerMemberId = member.Id };
        db.Accounts.Add(account);
        var movement = new Movement
        {
            RubroId = rubro.Id,
            OccurredOn = new DateOnly(2026, 1, 31),
            Amount = 123_456.78m,
            Merchant = "Heladería de prueba",
            AccountId = account.Id,
            Source = MovementSource.Notification,
            CreatedBy = member.Id,
        };
        db.Movements.Add(movement);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var loaded = await db.Movements.SingleAsync(m => m.Id == movement.Id, Ct);

        Assert.Equal(123_456.78m, loaded.Amount);
        Assert.Equal(new DateOnly(2026, 1, 31), loaded.OccurredOn);
        Assert.Equal(MovementSource.Notification, loaded.Source);
        Assert.Equal("Heladería de prueba", loaded.Merchant);
        Assert.Equal(account.Id, loaded.AccountId);
    }

    [Fact]
    public async Task Enums_are_stored_as_snake_case_text()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var account = new Account { Name = TestData.Unique("Card"), Kind = AccountKind.CreditCard };
        db.Accounts.Add(account);
        await db.SaveChangesAsync(Ct);

        var stored = await db.Database
            .SqlQuery<string>($"SELECT kind AS \"Value\" FROM accounts WHERE id = {account.Id}")
            .SingleAsync(Ct);

        Assert.Equal("credit_card", stored);
    }

    [Fact]
    public async Task Created_at_is_set_by_the_database_when_not_provided()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var member = new Member { DisplayName = TestData.Unique("New member"), Role = MemberRole.Admin };
        db.Members.Add(member);

        await db.SaveChangesAsync(Ct);

        Assert.NotEqual(default, member.CreatedAt);
    }

    [Fact]
    public async Task A_budget_month_round_trips_with_its_share()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var category = new Domain.Categories.Category { Name = TestData.Unique("Ahorros"), OpeningBalance = -1_500.50m };
        db.Categories.Add(category);
        db.BudgetAllocations.Add(new BudgetAllocation { Month = new DateOnly(2026, 2, 1), CategoryId = category.Id, Share = 0.3500m });
        var member = TestData.Member(db);
        db.IncomeEntries.Add(new IncomeEntry { MemberId = member.Id, CreatedBy = member.Id, Kind = IncomeKind.Bonus, ReceivedOn = new DateOnly(2026, 2, 15), Amount = 2_000_000m });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var allocation = await db.BudgetAllocations.SingleAsync(a => a.CategoryId == category.Id, Ct);
        var loadedCategory = await db.Categories.SingleAsync(c => c.Id == category.Id, Ct);
        var income = await db.IncomeEntries.SingleAsync(i => i.MemberId == member.Id, Ct);

        Assert.Equal(0.35m, allocation.Share);
        Assert.Equal(-1_500.50m, loadedCategory.OpeningBalance);
        Assert.Equal(IncomeKind.Bonus, income.Kind);
    }

    [Fact]
    public async Task Devices_and_pairing_codes_round_trip()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var admin = TestData.Member(db);
        var rotatedAt = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var expiresAt = rotatedAt.AddMinutes(10);
        var device = new Device { Member = admin, Name = "Phone", Platform = DevicePlatform.Android, TokenHash = [9, 8, 7], TokenRotatedAt = rotatedAt };
        var code = new PairingCode { MemberId = admin.Id, CreatedBy = admin.Id, CodeHash = [5, 6], ExpiresAt = expiresAt };
        db.Devices.Add(device);
        db.PairingCodes.Add(code);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var loadedDevice = await db.Devices.Include(d => d.Member).SingleAsync(d => d.Id == device.Id, Ct);
        var loadedCode = await db.PairingCodes.SingleAsync(c => c.Id == code.Id, Ct);

        Assert.Equal(DevicePlatform.Android, loadedDevice.Platform);
        Assert.Equal(admin.Id, loadedDevice.Member.Id);
        Assert.Equal([9, 8, 7], loadedDevice.TokenHash);
        Assert.Equal(rotatedAt, loadedDevice.TokenRotatedAt);
        Assert.Equal([5, 6], loadedCode.CodeHash);
        Assert.Equal(expiresAt, loadedCode.ExpiresAt);
        Assert.Equal(admin.Id, loadedCode.CreatedBy);
    }

    [Fact]
    public async Task A_created_at_set_by_the_app_is_kept()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var importedAt = new DateTimeOffset(2025, 6, 30, 23, 59, 0, TimeSpan.Zero);
        var member = new Member { DisplayName = TestData.Unique("Imported"), CreatedAt = importedAt };
        db.Members.Add(member);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var loaded = await db.Members.SingleAsync(m => m.Id == member.Id, Ct);

        Assert.Equal(importedAt, loaded.CreatedAt);
    }

    [Fact]
    public async Task Timestamps_with_a_local_offset_are_stored_as_the_same_instant_in_utc()
    {
        // Bogotá time (-05:00). PostgreSQL only accepts UTC, so this would throw without the converter.
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var bogota = new DateTimeOffset(2026, 1, 31, 20, 0, 0, TimeSpan.FromHours(-5));
        var category = new Domain.Categories.Category { Name = TestData.Unique("Archived"), CreatedAt = bogota, ArchivedAt = bogota };
        db.Categories.Add(category);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var loaded = await db.Categories.SingleAsync(c => c.Id == category.Id, Ct);

        Assert.Equal(bogota, loaded.CreatedAt); // same instant...
        Assert.Equal(TimeSpan.Zero, loaded.CreatedAt.Offset); // ...stored in UTC
        Assert.Equal(new DateTimeOffset(2026, 2, 1, 1, 0, 0, TimeSpan.Zero), loaded.ArchivedAt);
    }

    [Fact]
    public async Task Opening_balance_and_kind_default_to_zero_and_del_mes_in_the_database()
    {
        await using var db = postgres.CreateContext();
        await using var tx = await db.Database.BeginTransactionAsync(Ct);
        var id = Guid.CreateVersion7();

        await db.Database.ExecuteSqlAsync($"INSERT INTO categories (id, name, sort_order, color) VALUES ({id}, {TestData.Unique("Raw")}, 0, '#5BD46A')", Ct);

        var stored = await db.Categories.Where(c => c.Id == id).Select(c => new { c.OpeningBalance, c.Kind }).SingleAsync(Ct);
        Assert.Equal(0m, stored.OpeningBalance);
        Assert.Equal(CategoryKind.Spending, stored.Kind);
    }
}
