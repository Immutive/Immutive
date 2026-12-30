using System.Diagnostics;
using System.Globalization;
using Immutive.Optimize;
using Immutive.Optimize.CompilerServices;
using Immutive.ValueCollections;
using MemoStudy;

public static partial class Cases
{
    private sealed record Method(string Name, Func<Func<int,long>> Create);
    private static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Direct evaluation disagrees.");
    }

    public static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Console.WriteLine("scenario,method,round,operations,ns_op,B_op,gen0,gen1,gen2,checksum");
        Apps();
        History();
        Trees();
    }

    // Validate each operation on an independent instance. Include the first miss, but
    // exclude fixture construction and cache construction from replay measurements.
    private static void Replay(string scenario, int count, params Method[] variants)
    {
        var oracle = variants[0].Create();
        var expected = Enumerable.Range(0,count).Select(i => oracle(i)).ToArray();
        foreach (var method in variants)
        {
            var check = method.Create();
            for (int i = 0; i < count; i++) Require(expected[i] == check(i));
        }
        long sum = expected.Sum();
        for (int round = 0; round < 20; round++)
        for (int j = 0; j < variants.Length; j++)
        {
            int k = (round / 2 + (round % 2 == 0 ? j : variants.Length - 1 - j)) % variants.Length;
            var method = variants[k];
            var run = method.Create();
            long check = 0;
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++) check += run(i);
            double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / count;
            double allocated = (GC.GetAllocatedBytesForCurrentThread() - bytes) / (double)count;
            g0 = GC.CollectionCount(0) - g0;
            g1 = GC.CollectionCount(1) - g1;
            g2 = GC.CollectionCount(2) - g2;
            Require(check == sum);
            Console.WriteLine($"{scenario},{method.Name},{round},{count},{ns:F3},{allocated:F3},{g0},{g1},{g2},{check}");
            GC.KeepAlive(run);
        }
    }

    private static long Full(ValueList<int> rows) => rows.Sum(static x => (long)x);
    private static void History()
    {
        foreach (int versions in new[] { 1, 2, 16, 128 })
        {
            var first = new ValueList<int>(Enumerable.Range(0,1024));
            var rows = new List<ValueList<int>> { first };
            for (int i = 1; i < versions; i++) rows.Add(rows[^1].SetItem(i, -i));
            // Same versions throughout. One forward sweep, then wrap or undo/redo.
            foreach (bool edit in new[] { false, true })
            {
                if (versions == 1 && edit) continue;
                string name = $"vc-{versions}-" + (edit ? "edit" : "read");
                const int count = 512;
                ValueList<int> At(int i) => rows[i % versions];
                Func<int,long> Observe(bool explain)
                {
                    Edits<int>? edits = new();
                    Observation<int>? site = null;
                    return i =>
                    {
                        var input = At(i);
                        if (edit && i % versions != 0) edits!.Record(At(i - 1), input, i % versions);
                        // The wrap is an unrecorded jump, never invent a connecting edit.
                        return Observation<int>.Select(input, ref edits, ref site, explain)
                            ?.WideSum(input, static x => (long)x) ?? Full(input);
                    };
                }
                var before = Optimization.Current;
                var trace = Observe(true);
                for (int i = 0; i < count; i++) Require(Full(At(i)) == trace(i));
                var after = Optimization.Current;
                Console.Error.WriteLine($"{name} scans={after.Scans-before.Scans} hits={after.Hits-before.Hits} updates={after.Updates-before.Updates} bypasses={after.Bypasses-before.Bypasses}");
                Replay(name, count,
                    new("direct", () => i => Full(At(i))),
                    new("observation", () => Observe(false)),
                    new("identity", () =>
                    {
                        var memo = Memoization.ByIdentity<ValueList<int>,long>(Full);
                        return i => memo.Get(At(i));
                    }),
                    new("value128", () =>
                    {
                        var memo = Memoization.ByValue<ValueList<int>,long>(Full, EqualityComparer<ValueList<int>>.Default, 128);
                        return i => memo.Get(At(i));
                    }));
            }

            Replay($"hash-{versions}", 32768,
                new("HashCache", () => i => rows[i % versions].GetHashCode()),
                new("identity", () =>
                {
                    var memo = Memoization.ByIdentity<ValueList<int>,int>(x => x.GetHashCode());
                    return i => memo.Get(rows[i % versions]);
                }));
        }

        // Removing a prefix failure by combining in another order is unsound.
        var input = new[] { int.MaxValue, 1, -1 };
        Require(checked(input[0] + (input[1] + input[2])) == int.MaxValue);
        var site = new Observation<int>(new(), false);
        try { site.Sum(input, x => x, false); throw new Exception("lost overflow"); }
        catch (OverflowException) { }
        Require(site.Sum(new[] {1,2}, x => x, false) == 3);
    }

    private static void Trees()
    {
        const int n = 4096;
        foreach (int pages in new[] { 1, 32, 128 })
        {
            var root = Shared<int>.Create(n, i => i);
            Shared<int> Branch(int delta)
            {
                var next = root;
                for (int i = 0; i < pages; i++) next = next.SetItem(i * 32, delta);
                return next;
            }
            var a = Branch(-1);
            var b = Branch(-2);
            Shared<int>[] trace = [root,a,root,b,root,a,b,a];
            Shared<int> At(int i) => trace[i % trace.Length];
            foreach (int work in new[] { 0, 32 })
            {
                string name = $"tree-{pages}-{work}";
                long Project(int x)
                {
                    uint v = (uint)x;
                    for (int i = 0; i < work; i++) v = unchecked(1664525 * v + 1013904223);
                    return v; // 4096 uint terms fit, even in any partial sum.
                }
                long Visit(Shared<int>.Node node, Func<Shared<int>.Node,long> recurse)
                {
                    if (node is Shared<int>.Branch pair) return recurse(pair.Left) + recurse(pair.Right);
                    var leaf = (Shared<int>.Page)node;
                    long sum = 0;
                    for (int i = 0; i < leaf.Count; i++) sum += Project(leaf[i]);
                    return sum;
                }
                Func<int,long> Nodes(bool log)
                {
                    int projected = 0;
                    Func<Shared<int>.Node,long> lookup = null!;
                    lookup = Memoization.ByIdentity<Shared<int>.Node,long>(x =>
                    {
                        if (log && x is Shared<int>.Page) projected += x.Count;
                        return Visit(x, lookup);
                    }).Get;
                    return i =>
                    {
                        int old = projected;
                        long value = lookup(At(i).Root);
                        if (log) Console.Error.WriteLine($"{name} step={i} node-terms={projected-old}");
                        return value;
                    };
                }
                Func<int,long> Last(bool log)
                {
                    Fold<int,long>? fold = null;
                    return i =>
                    {
                        fold = fold?.Update(At(i)) ?? Fold<int,long>.Capture(At(i), Project, (a,b) => a+b, (a,b) => a==b);
                        if (log) Console.Error.WriteLine($"{name} step={i} fold-terms={fold.Stats.Projected}");
                        return fold.Value;
                    };
                }
                var nodes = Nodes(true);
                var last = Last(true);
                for (int i = 0; i < trace.Length; i++) Require(nodes(i) == last(i));
                foreach (int reads in new[] { 4, 128 })
                Replay($"{name}-n{reads}", reads,
                    new("direct", () => i => At(i).Sum(Project)),
                    new("fold", () => Last(false)),
                    new("node", () => Nodes(false)),
                    new("root", () =>
                    {
                        var memo = Memoization.ByIdentity<Shared<int>,long>(x => x.Sum(Project));
                        return i => memo.Get(At(i));
                    }));
            }
        }
    }
}
