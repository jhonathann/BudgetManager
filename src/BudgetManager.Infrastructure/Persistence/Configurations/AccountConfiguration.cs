using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Members;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BudgetManager.Infrastructure.Persistence.Configurations;

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> entity)
    {
        entity.ToTable("accounts", t => t.HasCheckConstraint("ck_accounts_fixed_monthly_contribution", "fixed_monthly_contribution > 0"));
        entity.Property(a => a.Id).ValueGeneratedNever();
        entity.HasOne<Member>().WithMany().HasForeignKey(a => a.OwnerMemberId);
        entity.IsSnakeCaseEnum(a => a.Kind, "accounts", "kind");
        entity.Property(a => a.FixedMonthlyContribution).HasPrecision(14, 2);

        // Names are unique among the active accounts of one institution, capitals ignored; the accounts without one
        // count as one institution (nulls not distinct).
        entity.Property(a => a.Name).UseCollation(Collations.CaseInsensitive);
        entity.Property(a => a.Institution).UseCollation(Collations.CaseInsensitive);
        entity.HasIndex(a => new { a.Institution, a.Name }).IsUnique().AreNullsDistinct(false).HasFilter("archived_at IS NULL");
        entity.Property(a => a.CreatedAt).HasDefaultValueSql("now()");
    }
}

/// <summary>An account's records (D35): at most one a day; neither the value before nor the value after below nothing.</summary>
internal sealed class AccountEntryConfiguration : IEntityTypeConfiguration<AccountEntry>
{
    public void Configure(EntityTypeBuilder<AccountEntry> entity)
    {
        entity.ToTable("account_entries", t =>
        {
            t.HasCheckConstraint("ck_account_entries_value_before", "value_before >= 0");
            t.HasCheckConstraint("ck_account_entries_value_after", "value_before + contribution >= 0");
        });
        entity.Property(e => e.Id).ValueGeneratedNever();
        entity.HasOne<Account>().WithMany().HasForeignKey(e => e.AccountId);
        entity.HasOne<Member>().WithMany().HasForeignKey(e => e.CreatedBy);
        entity.HasIndex(e => new { e.AccountId, e.RecordedOn }).IsUnique();
        entity.Property(e => e.ValueBefore).HasPrecision(14, 2);
        entity.Property(e => e.Contribution).HasPrecision(14, 2);
        entity.Property(e => e.CreatedAt).HasDefaultValueSql("now()");
    }
}
