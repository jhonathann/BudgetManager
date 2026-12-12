namespace BudgetManager.Domain.Movements;

/// <summary>A purchase (positive amount) or refund (negative amount), always in a rubro.</summary>
public class Movement
{
    /// <summary>Generated on the device, so offline uploads can be retried safely (D6).</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid RubroId { get; set; }

    public DateOnly OccurredOn { get; set; }

    public decimal Amount { get; set; }

    public string? Merchant { get; set; }

    public string? Note { get; set; }

    /// <summary>What it was paid with (optional in the MVP).</summary>
    public Guid? AccountId { get; set; }

    public MovementSource Source { get; set; } = MovementSource.Manual;

    /// <summary>The member who logged it.</summary>
    public Guid CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
}

public enum MovementSource
{
    Manual,
    Notification,
    Import,
}
