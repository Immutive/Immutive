using Immutive.ValueCollections;
using Product.Optimized;
using Set = Immutive.ValueCollections.ValueSortedSet<int>;

internal static class Checks
{
    private static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Incorrect result or automatic path");
    }

    public static void Run()
    {
        Require(Sites.Count == 6);
        Set a = new(Enumerable.Range(1, 32));
        var ids = new[] { 1, 2, 3 };
        Require(Query.Covers(a, ids) && Relations.Last == Route.Original);
        ids[0] = -1;
        Require(!Query.Covers(a, ids) && Relations.Last == Route.Original);
        Require(!Query.Covers(a, new ValueArray<int>(ids)) && Relations.Last == Route.ArrayProbe);
        Require(Query.Covers(a, new Set([2])) && Relations.Last == Route.TreeProbe);
        Require(Query.Covers(a, a.Remove(2)) && Relations.Last == Route.Merge);
        Require(!Query.Same(a, a.Remove(2)) && Relations.Last == Route.Size);
        Require(Query.Same(a, a) && Relations.Last == Route.Identity);
        // A length mismatch must not prove a membership mismatch for arbitrary input.
        Require(Query.Same(new Set([1]), new ValueArray<int>([1, 1])) && Relations.Last == Route.Original);
        var reverse = new Set(a, Comparer<int>.Create((x,y) => y.CompareTo(x)));
        Require(Query.Same(a, reverse) && Relations.Last == Route.Original);
        var byAbs = new Absolute();
        var absolute = new Set([-1], byAbs, byAbs);
        Require(Query.Same(absolute, new Set([1])) && Relations.Last == Route.Original);
        Require(!Query.Same(new Set([1]), absolute) && Relations.Last == Route.Original);
        try { Query.Covers(a, null!); throw new Exception("missing null check"); }
        catch (ArgumentNullException e) { Require(e.ParamName == "other"); }
        int effects = 0;
        IEnumerable<int> Broken() { ++effects; yield return 2; throw new FormatException(); }
        try { Query.Covers(a, Broken()); throw new Exception("skipped enumeration"); }
        catch (FormatException) { Require(effects == 1 && Relations.Last == Route.Original); }

        // The exhaustive domain below is too small for an 8:1 size disparity.
        var edge = new Set([int.MinValue, int.MaxValue]);
        var extended = a.Add(int.MinValue).Add(int.MaxValue);
        Require(Query.StrictlyWithin(edge, extended) && Relations.Last == Route.TreeProbe);
        Require(Query.Any(edge, extended) && Relations.Last == Route.TreeProbe);
        Require(!Query.Any(edge, a) && Relations.Last == Route.TreeProbe);
        Require(!Query.Covers(a, edge) && Relations.Last == Route.TreeProbe);
        Require(Query.Same(edge, new Set(edge)) && Relations.Last == Route.Merge);

        var repeated = new ValueArray<int>(Enumerable.Repeat(3, a.Count));
        Require(Query.Covers(a, repeated) && Relations.Last == Route.HashFallback);
        Relations.DisableCostGuard = true;
        Require(Query.Covers(a, repeated) && Relations.Last == Route.ArrayProbe);
        Relations.DisableCostGuard = false;
        Require(Query.Covers(a, repeated.RemoveAt(0)) && Relations.Last == Route.ArrayProbe);

        // Exhaustive combinations of all subsets of six keys. Distinct instances,
        // identical snapshots, mutable arrays and immutable arrays with duplicates.
        var sets = Enumerable.Range(0, 64).Select(mask => new Set(
            Enumerable.Range(-3, 6).Where(i => ((mask >> (i + 3)) & 1) != 0))).ToArray();
        int checks = 0;
        foreach (var left in sets)
        foreach (var right in sets)
        {
            var duplicate = right.Concat(right).ToArray();
            foreach (var other in new IEnumerable<int>[] { right, new Set(right), duplicate, new ValueArray<int>(duplicate) })
            {
                Require(Query.Covers(left, other) == Sites.PlainIsSupersetOf(left, other));
                Require(Query.StrictlyCovers(left, other) == Sites.PlainIsProperSupersetOf(left, other));
                Require(Query.Within(left, other) == Sites.PlainIsSubsetOf(left, other));
                Require(Query.StrictlyWithin(left, other) == Sites.PlainIsProperSubsetOf(left, other));
                Require(Query.Same(left, other) == Sites.PlainSetEquals(left, other));
                Require(Query.Any(left, other) == Sites.PlainOverlaps(left, other));
                checks += 6;
                if (other is ValueArray<int>)
                {
                    Relations.DisableCostGuard = true;
                    Require(Query.Covers(left, other) == Sites.PlainIsSupersetOf(left, other));
                    Relations.DisableCostGuard = false;
                    checks++;
                }
            }
        }
        Console.WriteLine($"PASS {Sites.Count} intercepted sites, {checks} comparisons. Mutable/custom -> original, array -> probe/hash, sorted -> size/tree/merge.");
    }

    private sealed class Absolute : IComparer<int>, IEqualityComparer<int>
    {
        public int Compare(int a, int b) => Math.Abs((long)a).CompareTo(Math.Abs((long)b));
        public bool Equals(int a, int b) => Compare(a,b) == 0;
        public int GetHashCode(int a) => Math.Abs((long)a).GetHashCode();
    }
}
