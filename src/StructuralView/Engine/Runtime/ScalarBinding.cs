using System.Globalization;

namespace Immutive.StructuralView.Engine;

internal sealed record EqualityRule<T>(IEqualityComparer<T> Comparer, string? PolicyId)
{
    internal IInspectionEquality Policy => InspectionIdentity.CreateTyped(Comparer, PolicyId);
}

// Shared by all occurrences of a scalar or key in the same definition.
// Contains no input, path or evaluation state.
internal class ScalarMetadata(IInspectionEquality policy, Func<object?, CultureInfo, string?>? formatter,
    Func<object?, CultureInfo, string?>? standard)
{
    private static class Default<T>
    {
        internal static readonly ScalarMetadata Instance = new(InspectionEquality<T>.Default, null, null);
    }

    internal static ScalarMetadata Create<T>(IEqualityComparer<T>? comparer, string? policyId)
    {
        var equality = InspectionIdentity.CreateTyped(comparer, policyId);
        return ReferenceEquals(equality, InspectionEquality<T>.Default) ? Default<T>.Instance : new(equality, null, null);
    }

    internal IInspectionEquality Policy { get; } = policy ?? throw new ArgumentNullException(nameof(policy));
    internal Func<object?, CultureInfo, string?>? Formatter { get; } = formatter;
    internal Func<object?, CultureInfo, string?>? StandardFormatter { get; } = standard;
}

// An atomic value has no descendants. Its node needs the bound equality
// and formatting rules, but no traversal state or copy of the ancestor set.
internal sealed partial class ScalarBinding<T>(EqualityRule<T>? equality,
    Func<object?,CultureInfo,string?>? formatter,Func<object?,CultureInfo,string?>? standard)
    : ScalarMetadata(equality?.Policy ?? InspectionEquality<T>.Default, formatter, standard)
{
    internal IEqualityComparer<T> Comparer { get; }=equality?.Comparer??EqualityComparer<T>.Default;
    internal bool UsesNativeScalarEquality { get; } = equality is null;
    internal IInspectionEquality? ExplicitScalarPolicy=>Policy.Kind != EqualityPolicyKind.Default ? Policy : null;

    internal static bool PolicyEquals(T before, T after, IEqualityComparer<T> comparer)
        => before is null || after is null ? before is null && after is null : comparer.Equals(before, after);

    internal StructureNode.Scalar CreateNode(object? value,PathSegment segment)
        => new(segment,value,this);
}
