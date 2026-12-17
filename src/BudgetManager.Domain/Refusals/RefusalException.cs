namespace BudgetManager.Domain.Refusals;

/// <summary>
/// A request the rules refuse (D25). Services throw one of the three kinds below; the API turns each into a
/// problem response in one place, and the server tool prints the message. The message is in English and safe to
/// show the operator and to log; the screens show their own Spanish text for each kind.
/// </summary>
public abstract class RefusalException(string message) : Exception(message);

/// <summary>What the request names doesn't exist (404).</summary>
public sealed class NotFoundException(string message) : RefusalException(message);

/// <summary>
/// The request clashes with the current state (409): a name already taken, a parent that is archived, the
/// last admin.
/// </summary>
public sealed class ConflictException(string message) : RefusalException(message);

/// <summary>A value breaks a rule (400), named by the request field it came from, so a form can show it there.</summary>
public sealed class InvalidValueException(string field, string message) : RefusalException(message)
{
    /// <summary>The request field, as it is spelled on the wire (camelCase).</summary>
    public string Field { get; } = field;
}
