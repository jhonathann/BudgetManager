using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Members;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BudgetManager.Infrastructure.Persistence.Configurations;

/// <summary>The savings split's calculations (D35, #183): several a month, found by it.</summary>
internal sealed class SplitCalculationConfiguration : IEntityTypeConfiguration<SplitCalculation>
{
    public void Configure(EntityTypeBuilder<SplitCalculation> entity)
    {
        entity.ToTable("split_calculations", t => t.HasCheckConstraint("ck_split_calculations_month", "EXTRACT(DAY FROM month) = 1"));
        entity.Property(c => c.Id).ValueGeneratedNever();
        entity.HasOne<Member>().WithMany().HasForeignKey(c => c.CalculatedBy);
        entity.HasMany(c => c.Parts).WithOne().HasForeignKey(p => p.CalculationId);
        entity.HasIndex(c => c.Month);
    }
}

/// <summary>A calculation's parts: one an account, more than 0.</summary>
internal sealed class SplitPartConfiguration : IEntityTypeConfiguration<SplitPart>
{
    public void Configure(EntityTypeBuilder<SplitPart> entity)
    {
        entity.ToTable("split_parts", t => t.HasCheckConstraint("ck_split_parts_amount", "amount > 0"));
        entity.HasKey(p => new { p.CalculationId, p.AccountId });
        entity.HasOne<Account>().WithMany().HasForeignKey(p => p.AccountId);
        entity.Property(p => p.Amount).HasPrecision(14, 2);
    }
}
