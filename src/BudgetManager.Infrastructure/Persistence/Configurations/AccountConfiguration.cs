using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Members;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BudgetManager.Infrastructure.Persistence.Configurations;

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> entity)
    {
        entity.ToTable("accounts");
        entity.Property(a => a.Id).ValueGeneratedNever();
        entity.HasOne<Member>().WithMany().HasForeignKey(a => a.OwnerMemberId);
        entity.IsSnakeCaseEnum(a => a.Kind, "accounts", "kind");
        entity.Property(a => a.CreatedAt).HasDefaultValueSql("now()");
    }
}
