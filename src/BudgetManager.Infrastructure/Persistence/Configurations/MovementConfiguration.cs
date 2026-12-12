using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Categories;
using BudgetManager.Domain.Members;
using BudgetManager.Domain.Movements;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BudgetManager.Infrastructure.Persistence.Configurations;

internal sealed class MovementConfiguration : IEntityTypeConfiguration<Movement>
{
    public void Configure(EntityTypeBuilder<Movement> entity)
    {
        // Positive = spend, negative = refund, never zero.
        entity.ToTable("movements", t => t.HasCheckConstraint("ck_movements_amount", "amount <> 0"));
        entity.Property(m => m.Id).ValueGeneratedNever();
        entity.HasOne<Rubro>().WithMany().HasForeignKey(m => m.RubroId);
        entity.HasOne<Account>().WithMany().HasForeignKey(m => m.AccountId);
        entity.HasOne<Member>().WithMany().HasForeignKey(m => m.CreatedBy);
        entity.IsSnakeCaseEnum(m => m.Source, "movements", "source");
        entity.Property(m => m.Amount).HasPrecision(14, 2);

        // Monthly reports are range queries on occurred_on, by rubro.
        entity.HasIndex(m => m.OccurredOn);
        entity.HasIndex(m => new { m.RubroId, m.OccurredOn });
        entity.Property(m => m.CreatedAt).HasDefaultValueSql("now()");
    }
}
