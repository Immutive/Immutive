namespace Immutive.Invariants;

/// <summary>Generates checked Create and TryCreate factories and a private constructor.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class GenerateInvariantFactoryAttribute : Attribute;

/// <summary>Identifies a pure static Boolean rule. Its parameters receive the named properties in order.</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class InvariantAttribute(params string[] members) : Attribute
{
    /// <summary>Property names used as rule arguments and as targets of a failure.</summary>
    public IReadOnlyList<string> Members { get; } = Array.AsReadOnly((string[])members.Clone());

    /// <summary>Stable error code. The default is the method name.</summary>
    public string? Code { get; init; }
}

/// <summary>One failed rule, with its stable error code and affected property names.</summary>
public sealed record Violation(string Code, IReadOnlyList<string> Members);

/// <summary>Thrown by Create if one or more invariants fail before construction.</summary>
public sealed class InvariantException : ArgumentException
{
    /// <summary>Initializes the exception with all failures for this construction attempt.</summary>
    public InvariantException(IReadOnlyList<Violation> violations)
        : base("The supplied values violate one or more model invariants.")
        => Violations = Array.AsReadOnly(violations.ToArray());

    /// <summary>All applicable rule failures, in evaluation order.</summary>
    public IReadOnlyList<Violation> Violations { get; }
}
