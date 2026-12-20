using System;

namespace Immutive.Invariants;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class GenerateInvariantFactoryAttribute : Attribute;

[AttributeUsage(AttributeTargets.Method)]
public sealed class InvariantAttribute(params string[] members) : Attribute
{
    public string[] Members => (string[])members.Clone();
    public string? Code { get; init; }
}

public sealed record Violation(string Code, System.Collections.Generic.IReadOnlyList<string> Members);

public sealed class InvariantException(Violation violation) : ArgumentException(violation.Code)
{
    public Violation Violation { get; } = violation;
}
