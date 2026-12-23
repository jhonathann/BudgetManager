using BudgetManager.Domain.Members;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BudgetManager.Infrastructure.Persistence.Configurations;

internal sealed class MemberConfiguration : IEntityTypeConfiguration<Member>
{
    public void Configure(EntityTypeBuilder<Member> entity)
    {
        // A colour is "#RRGGBB" in upper case; which colours are allowed is the palette's rule (MemberColors), checked
        // where it is set, as for categories.
        entity.ToTable("members", t => t.HasCheckConstraint("ck_members_color", "color ~ '^#[0-9A-F]{6}$'"));
        entity.Property(m => m.Id).ValueGeneratedNever();
        entity.Property(m => m.Color).HasMaxLength(7);
        entity.HasIndex(m => m.DisplayName).IsUnique();
        entity.IsSnakeCaseEnum(m => m.Role, "members", "role");
        entity.Property(m => m.CreatedAt).HasDefaultValueSql("now()");
    }
}

internal sealed class DeviceConfiguration : IEntityTypeConfiguration<Device>
{
    public void Configure(EntityTypeBuilder<Device> entity)
    {
        // A revoked device always says why, and only a revoked device has a reason.
        entity.ToTable("devices", t => t.HasCheckConstraint("ck_devices_revoked_reason_set", "(revoked_at IS NULL) = (revoked_reason IS NULL)"));
        entity.Property(d => d.Id).ValueGeneratedNever();
        entity.HasOne(d => d.Member).WithMany().HasForeignKey(d => d.MemberId);
        entity.HasOne<PairingCode>().WithMany().HasForeignKey(d => d.PairingCodeId);
        entity.IsSnakeCaseEnum(d => d.Platform, "devices", "platform");
        entity.HasIndex(d => d.TokenHash).IsUnique();
        entity.HasIndex(d => d.PendingTokenHash).IsUnique();
        entity.IsSnakeCaseEnum(d => d.RevokedReason, "devices", "revoked_reason");
        entity.Property(d => d.CreatedAt).HasDefaultValueSql("now()");
    }
}

internal sealed class RetiredDeviceTokenConfiguration : IEntityTypeConfiguration<RetiredDeviceToken>
{
    public void Configure(EntityTypeBuilder<RetiredDeviceToken> entity)
    {
        entity.ToTable("device_retired_tokens");
        entity.HasKey(t => t.TokenHash);
        entity.HasOne<Device>().WithMany().HasForeignKey(t => t.DeviceId);
    }
}

internal sealed class PairingCodeConfiguration : IEntityTypeConfiguration<PairingCode>
{
    public void Configure(EntityTypeBuilder<PairingCode> entity)
    {
        entity.ToTable("pairing_codes");
        entity.Property(p => p.Id).ValueGeneratedNever();
        entity.HasOne<Member>().WithMany().HasForeignKey(p => p.MemberId);
        entity.HasOne<Member>().WithMany().HasForeignKey(p => p.CreatedBy);
        entity.HasOne<Device>().WithMany().HasForeignKey(p => p.CreatedByDeviceId);
        // Unique among unused codes only: used codes are kept as history and may repeat a value.
        entity.HasIndex(p => p.CodeHash).IsUnique().HasFilter("used_at IS NULL");
        entity.Property(p => p.CreatedAt).HasDefaultValueSql("now()");
    }
}
