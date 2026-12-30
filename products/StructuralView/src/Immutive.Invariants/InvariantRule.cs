using System.ComponentModel;

namespace Immutive.Invariants;

/// <summary>One declaration in a generated model's Rules list. A single check never validates the whole model.</summary>
public sealed class InvariantRule<TInput> where TInput : struct
{
    private readonly Func<TInput, bool?> predicate;

    /// <summary>For generated code. Copies the member names in argument order.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public InvariantRule(string code, ReadOnlySpan<string> members, Func<TInput, bool?> predicate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        if (members.IsEmpty) throw new ArgumentException("Expected an input.", nameof(members));
        ArgumentNullException.ThrowIfNull(predicate);
        Code = code;
        Members = [.. members];
        this.predicate = predicate;
    }

    /// <summary>Diagnostic code. Multiple declarations can have the same code and members.</summary>
    public string Code { get; }

    /// <summary>Declared inputs in argument order, not a list of fields the caller can edit.</summary>
    public IReadOnlyList<string> Members { get; }

    /// <summary>Inclusive integer bounds of this Range declaration, if supplied by the generator. Other rules may further restrict the values.</summary>
    public (int Minimum, int Maximum)? DeclaredRange { get; init; }

    /// <summary>True for success, false for failure, null when a required reference prevents this rule from running.</summary>
    public bool? IsSatisfied(TInput input) => predicate(input);
}
