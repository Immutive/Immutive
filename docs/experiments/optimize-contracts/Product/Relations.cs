using Immutive.ValueCollections;
using Set = Immutive.ValueCollections.ValueSortedSet<int>;

namespace Product.Optimized;

internal enum Relation { IsSubsetOf, IsProperSubsetOf, IsSupersetOf, IsProperSupersetOf, SetEquals, Overlaps }
internal enum Route { Original, HashFallback, ArrayProbe, Size, TreeProbe, Merge, Identity }

internal static class Relations
{
    [ThreadStatic] internal static Route Last; // observe the actual path, including dispatch cost

    [ThreadStatic] internal static bool DisableCostGuard; // ablation only

    private static bool Known(Set set) =>
        ReferenceEquals(set.ElementComparer, EqualityComparer<int>.Default) &&
        ReferenceEquals(set.OrderingComparer, Comparer<int>.Default);

    // null requests the original operation with the original operands.
    internal static bool? Try(Relation op, Set a, IEnumerable<int> other)
    {
        Last = Route.Original;
        if (a is null || !Known(a)) return null;
        bool any = op == Relation.Overlaps;

        // An array can contain duplicates. Its length is NOT a set cardinality.
        if (other is ValueArray<int> array && (any || op == Relation.IsSupersetOf))
        {
            // The original hash build can win when repeated probes outnumber
            // distinct keys. A rough crossover, not a guarantee for early misses.
            if (!any && !DisableCostGuard && array.Count >= a.Count)
            {
                Last = Route.HashFallback;
                return null;
            }
            Last = Route.ArrayProbe;
            foreach (int x in array.AsSpan())
                if (a.Contains(x) == any) return any;
            return !any;
        }
        if (other is not Set b || !Known(b)) return null;
        bool strict = op is Relation.IsProperSubsetOf or Relation.IsProperSupersetOf;
        if (ReferenceEquals(a, b))
        {
            Last = Route.Identity;
            return any ? a.Count > 0 : !strict;
        }

        // Normalize to a ⊆ b, or an intersection with the smaller set on the left.
        if (op is Relation.IsSupersetOf or Relation.IsProperSupersetOf || any && a.Count > b.Count)
            (a, b) = (b, a);
        Last = Route.Size;
        if (!any && (a.Count > b.Count || (strict && a.Count == b.Count) ||
            (op == Relation.SetEquals && a.Count != b.Count))) return false;
        if (a.Count == 0) return !any;

        // Cost heuristic only. Either execution plan must agree for every accepted pair.
        if (a.Count <= b.Count / 8)
        {
            Last = Route.TreeProbe;
            foreach (int x in a)
                if (b.Contains(x) == any) return any;
            return !any;
        }

        Last = Route.Merge;
        using var it = b.GetEnumerator();
        bool available = it.MoveNext();
        foreach (int x in a)
        {
            // Keep the first candidate >= x for the next step when we overshoot.
            while (available && it.Current < x) available = it.MoveNext();
            if (!available) return false;
            if ((it.Current == x) == any) return any;
        }
        return !any;
    }
}
