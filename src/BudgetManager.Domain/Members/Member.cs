namespace BudgetManager.Domain.Members;

/// <summary>A family member who uses the app.</summary>
public class Member
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string DisplayName { get; set; }

    public MemberRole Role { get; set; } = MemberRole.Member;

    /// <summary>The member's colour, "#RRGGBB", one of <see cref="MemberColors.Palette"/> (#91).</summary>
    public string Color { get; set; } = MemberColors.Palette[0];

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When set, the member can no longer use the app and their devices are revoked.</summary>
    public DateTimeOffset? DeactivatedAt { get; set; }
}

public enum MemberRole
{
    Admin,
    Member,
}
