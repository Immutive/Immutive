using System.Collections.Frozen;
using System.Collections.Immutable;

namespace Immutive.StructuralView.Engine;

internal class BclCollectionPolicies
{
    internal static readonly BclCollectionPolicies Instance = new();
    // Native sorted structures expose order, not a hash equality policy. Accept
    // only known string ordinal policies or the default non-string ordering
    // under the documented order/equality coherence contract.
    private static IEqualityComparer<T> FromOrdering<T>(IComparer<T> ordering)
    {
        if (typeof(T)==typeof(string))
        {
            if (ReferenceEquals(ordering,StringComparer.Ordinal) || ReferenceEquals(ordering,StringComparer.OrdinalIgnoreCase))
                return (IEqualityComparer<T>)ordering;
        }
        else if (ReferenceEquals(ordering,Comparer<T>.Default)) return EqualityComparer<T>.Default;
        throw new NotSupportedException("Sorted collection ordering has no known compatible hash equality policy. Use a supported ordering or AsScalar.");
    }

    internal virtual (IEqualityComparer<K> Key,IEqualityComparer<V> Value,bool Ordered) MapPolicy<K,V>(IReadOnlyDictionary<K,V> map) where K:notnull
        => map switch
        {
            OrderedDictionary<K,V> x => (x.Comparer,EqualityComparer<V>.Default,true),
            Dictionary<K,V> x => (x.Comparer,EqualityComparer<V>.Default,false),
            ImmutableDictionary<K,V> x => (x.KeyComparer,x.ValueComparer,false),
            FrozenDictionary<K,V> x => (x.Comparer,EqualityComparer<V>.Default,false),
            SortedDictionary<K,V> x => (FromOrdering(x.Comparer),EqualityComparer<V>.Default,false),
            SortedList<K,V> x => (FromOrdering(x.Comparer),EqualityComparer<V>.Default,false),
            ImmutableSortedDictionary<K,V> x => (FromOrdering(x.KeyComparer),x.ValueComparer,false),
            _ => throw new NotSupportedException("Dictionary equality policy is unknown. Use a supported map or AsScalar.")
        };
    internal virtual IEqualityComparer<T> SetPolicy<T>(IReadOnlySet<T> set) => set switch
    {
        HashSet<T> x => x.Comparer,
        ImmutableHashSet<T> x => x.KeyComparer,
        FrozenSet<T> x => x.Comparer,
        SortedSet<T> x => FromOrdering(x.Comparer),
        ImmutableSortedSet<T> x => FromOrdering(x.KeyComparer),
        _ => throw new NotSupportedException("Set equality policy is unknown. Use a supported set or AsScalar.")
    };


    internal virtual IEqualityComparer<T> SequencePolicy<T>(IEnumerable<T> source) =>
        EqualityComparer<T>.Default;

    internal virtual GroupKind SequenceKind<T>(IEnumerable<T> source) =>
        source is IReadOnlySet<T> or System.Collections.IDictionary
            ? throw new NotSupportedException("Collection domain erased or unsupported.")
            : GroupKind.Sequence;

    internal void RequireDefaultSequencePolicy<T>(IEnumerable<T> source)
    {
        _ = SequenceKind(source);
        if (!ReferenceEquals(SequencePolicy(source), EqualityComparer<T>.Default))
            throw new NotSupportedException("ElementKey and a custom sequence element comparer cannot be combined.");
    }
}
