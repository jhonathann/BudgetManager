using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Movements;
using Microsoft.EntityFrameworkCore;

namespace BudgetManager.Infrastructure.Persistence;

/// <summary>The database session: one <see cref="DbSet{TEntity}"/> per table (docs/data-model.md).</summary>
public class BudgetDbContext(DbContextOptions<BudgetDbContext> options) : DbContext(options)
{
    public DbSet<Member> Members => Set<Member>();

    public DbSet<Device> Devices => Set<Device>();

    public DbSet<RetiredDeviceToken> RetiredDeviceTokens => Set<RetiredDeviceToken>();

    public DbSet<PairingCode> PairingCodes => Set<PairingCode>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<Concept> Concepts => Set<Concept>();

    public DbSet<Rubro> Rubros => Set<Rubro>();

    public DbSet<BudgetAllocation> BudgetAllocations => Set<BudgetAllocation>();

    public DbSet<IncomeEntry> IncomeEntries => Set<IncomeEntry>();

    public DbSet<Movement> Movements => Set<Movement>();

    public DbSet<Account> Accounts => Set<Account>();

    public DbSet<AccountEntry> AccountEntries => Set<AccountEntry>();

    public DbSet<SplitCalculation> SplitCalculations => Set<SplitCalculation>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // PostgreSQL timestamptz only accepts UTC. Convert any offset (e.g. Bogotá's -05:00) on save,
        // so code using local time can't crash a write.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        // Compares text ignoring upper and lower case but not accents (ICU "level 2"), for names that must be
        // unique among active items (D17). Nondeterministic, so equality and unique indexes follow it.
        modelBuilder.HasCollation(Collations.CaseInsensitive, locale: "und-u-ks-level2", provider: "icu", deterministic: false);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BudgetDbContext).Assembly);

        // Nothing is ever cascade-deleted: the tree is archived, not deleted (D17).
        foreach (var foreignKey in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
        {
            foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }
}
