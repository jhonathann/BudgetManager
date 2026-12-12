using BudgetManager.Domain.Budgeting;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BudgetManager.Infrastructure.Persistence.Configurations;

internal sealed class BudgetAllocationConfiguration : IEntityTypeConfiguration<BudgetAllocation>
{
    public void Configure(EntityTypeBuilder<BudgetAllocation> entity)
    {
        entity.ToTable("budget_allocations", t =>
        {
            t.HasCheckConstraint("ck_budget_allocations_share", "share >= 0 AND share <= 1");
            t.HasCheckConstraint("ck_budget_allocations_month", "EXTRACT(DAY FROM month) = 1");
        });
        entity.HasKey(a => new { a.Month, a.CategoryId });
        entity.HasOne<Category>().WithMany().HasForeignKey(a => a.CategoryId);
        entity.Property(a => a.Share).HasPrecision(5, 4);
    }
}

internal sealed class IncomeEntryConfiguration : IEntityTypeConfiguration<IncomeEntry>
{
    public void Configure(EntityTypeBuilder<IncomeEntry> entity)
    {
        entity.ToTable("income_entries", t => t.HasCheckConstraint("ck_income_entries_amount", "amount > 0"));
        entity.Property(i => i.Id).ValueGeneratedNever();
        entity.HasOne<Member>().WithMany().HasForeignKey(i => i.MemberId);
        entity.HasOne<Member>().WithMany().HasForeignKey(i => i.CreatedBy);
        entity.IsSnakeCaseEnum(i => i.Kind, "income_entries", "kind");
        entity.Property(i => i.Amount).HasPrecision(14, 2);
        entity.HasIndex(i => i.ReceivedOn);
        entity.Property(i => i.CreatedAt).HasDefaultValueSql("now()");
    }
}
