using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace Immutive.Invariants;

/// <summary>Generates checked Create and TryCreate factories and a private constructor.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class GenerateInvariantFactoryAttribute : Attribute
{
    /// <summary>Also generate the typed Input and the Rules list for individual checks.</summary>
    public bool GenerateRules { get; init; }

    /// <summary>Generate Partial to check supplied values before all arguments are available.</summary>
    public bool GeneratePartial { get; init; }

    /// <summary>Resource type for member labels and failure messages. Omit it to use the model or assembly display resource, if any.</summary>
    public Type? ResourceType { get; init; }
}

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
/// <remarks>Different rules can share a code. A factory may reuse the same object across calls for one declaration. Count each entry in the current result and use Members to locate the affected properties.</remarks>
public sealed class Violation
{
    private readonly RuleMessage? message;
    private readonly Func<CultureInfo, string?>? label;
    private readonly string? labelKey;

    /// <summary>Used by generated factories to describe a failed rule or property constraint without storing the input.</summary>
    /// <remarks>The generator supplies the rule code, affected members and model type. For a translated property constraint it also supplies the resource type, attribute and any label override.</remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Violation(string code, ReadOnlySpan<string> members, Type model, Type? resourceType = null,
        ValidationAttribute? attribute = null, Func<CultureInfo, string?>? label = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(model);
        if (members.IsEmpty) throw new ArgumentException("Expected an affected property.", nameof(members));
        Code = code;
        // A ReadOnlyCollection over an array exposes the array via ICollection.SyncRoot.
        // Keep the copy private even when a generated factory reuses this descriptor.
        Members = [.. members];
        message = attribute == null
            ? RuleMessage.Rule(model, resourceType, code, Members)
            : RuleMessage.For(model, resourceType, members[0], attribute);
        if (attribute != null && label == null && resourceType != null)
            labelKey = model.Name + "_" + members[0];
        this.label = label;
    }

    /// <summary>Stable rule code, independent of the display language.</summary>
    public string Code { get; }

    /// <summary>Names of the affected properties in rule argument order.</summary>
    public IReadOnlyList<string> Members { get; }

    /// <summary>Inclusive integer bounds of this Range declaration, if supplied by the generator. Other rules may further restrict the values.</summary>
    public (int Minimum, int Maximum)? DeclaredRange { get; init; }

    /// <summary>Read the message in the requested language without rerunning the rule. Missing or malformed templates fall back to the code.</summary>
    public string GetMessage(CultureInfo language)
    {
        ArgumentNullException.ThrowIfNull(language);
        return message?.Read(language, label, labelKey) ?? Code;
    }
}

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
