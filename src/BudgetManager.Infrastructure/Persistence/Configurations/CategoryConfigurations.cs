using BudgetManager.Domain.Accounts;
using BudgetManager.Domain.Categories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BudgetManager.Infrastructure.Persistence.Configurations;

// Names are unique among active (not archived) rows only, so an archived name can be reused (D17), ignoring
// upper and lower case ("Comida" and "comida" are one name; accents still count): the name column uses the
// case-insensitive collation, which the unique index follows. A colour is "#RRGGBB" in upper case; which colours are
// allowed is the palette's rule (CategoryColors), checked where it is set: adding or reordering colours needs no
// migration, removing one does (its categories move to another).
internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> entity)
    {
        entity.ToTable("categories", t => t.HasCheckConstraint("ck_categories_color", "color ~ '^#[0-9A-F]{6}$'"));
        entity.Property(c => c.Id).ValueGeneratedNever();
        entity.Property(c => c.Name).UseCollation(Collations.CaseInsensitive);
        entity.Property(c => c.OpeningBalance).HasPrecision(14, 2).HasDefaultValue(0m);
        entity.Property(c => c.Color).HasMaxLength(7);
        entity.IsSnakeCaseEnum(c => c.Kind, table: "categories", column: "kind");
        entity.Property(c => c.Kind).HasDefaultValue(CategoryKind.Spending);
        entity.HasIndex(c => c.Name).IsUnique().HasFilter("archived_at IS NULL");
        entity.Property(c => c.CreatedAt).HasDefaultValueSql("now()");
    }
}

internal sealed class ConceptConfiguration : IEntityTypeConfiguration<Concept>
{
    public void Configure(EntityTypeBuilder<Concept> entity)
    {
        entity.ToTable("concepts");
        entity.Property(c => c.Id).ValueGeneratedNever();
        entity.Property(c => c.Name).UseCollation(Collations.CaseInsensitive);
        entity.HasOne(c => c.Category).WithMany(c => c.Concepts).HasForeignKey(c => c.CategoryId);
        entity.HasIndex(c => new { c.CategoryId, c.Name }).IsUnique().HasFilter("archived_at IS NULL");
        entity.Property(c => c.CreatedAt).HasDefaultValueSql("now()");
    }
}

internal sealed class RubroConfiguration : IEntityTypeConfiguration<Rubro>
{
    public void Configure(EntityTypeBuilder<Rubro> entity)
    {
        entity.ToTable("rubros");
        entity.Property(r => r.Id).ValueGeneratedNever();
        entity.Property(r => r.Name).UseCollation(Collations.CaseInsensitive);
        entity.HasOne(r => r.Concept).WithMany(c => c.Rubros).HasForeignKey(r => r.ConceptId);
        entity.HasIndex(r => new { r.ConceptId, r.Name }).IsUnique().HasFilter("archived_at IS NULL");
        entity.Property(r => r.CreatedAt).HasDefaultValueSql("now()");
        entity.Property(r => r.FedAccountId).HasColumnName("account_id"); // the data model's name
        entity.HasOne<Account>().WithMany().HasForeignKey(r => r.FedAccountId).OnDelete(DeleteBehavior.Restrict);
    }
}
