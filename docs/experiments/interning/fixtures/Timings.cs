using System.Diagnostics;
using System.Globalization;
using Interning;
using static Samples.Check;

namespace Samples;

internal static class Timings
{
    private const int N = 10_000;

    public static void Run()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Console.WriteLine("mode,n,unique,round,wire_bytes,ns_per_item,bytes_per_item,gen0,gen1,gen2,parents,children");
        foreach (int unique in new[] { N, N / 10, N / 100 })
        {
            var data = Enumerable.Range(0, N).Select(i => new ItemData
            {
                Label = "blue", Cost = new() { Code = " USD ", Amount = i % unique, Bias = 0 }
            }).ToArray();
            var plain = Catalog.Write(data);
            var preserve = Catalog.Write(data, true);
            (string Name, int Bytes, int Expected, Func<Item[]> Run)[] variants =
            [
                ("normal", plain.Length, N, () => Catalog.Read(plain)),
                ("preserve", preserve.Length, N, () => Catalog.Read(preserve, true)),
                ("after", plain.Length, unique, () => Catalog.Read(plain, after: InterningContext.CreateStrong())),
                ("during", plain.Length, unique, () => Catalog.Restore(plain, InterningContext.CreateStrong())),
                ("raw", 0, N, () => Build(data, 0)),
                ("A", 0, unique, () => Build(data, 1)),
                ("B", 0, unique, () => Build(data, 2))
            ];
            for (int round = -2; round < 7; round++)
            foreach (var variant in round % 2 == 0 ? variants : variants.Reverse())
            {
                int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                var items = variant.Run();
                double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / N;
                double bytes = (GC.GetAllocatedBytesForCurrentThread() - allocated) / (double)N;
                g0 = GC.CollectionCount(0) - g0;
                g1 = GC.CollectionCount(1) - g1;
                g2 = GC.CollectionCount(2) - g2;
                That(items.Length == N);
                for (int i = 0; i < N; i++)
                {
                    var p = items[i].Cost;
                    That(items[i].Label == "blue" && p.Code == "USD" && p.Bias == 0 && p.Amount == i % unique);
                }
                int parents = items.Distinct(ReferenceEqualityComparer.Instance).Count();
                int children = items.Select(x => x.Cost).Distinct(ReferenceEqualityComparer.Instance).Count();
                That(parents == variant.Expected && children == variant.Expected);
                if (round >= 0)
                    Console.WriteLine($"{variant.Name},{N},{unique},{round},{variant.Bytes},{ns:F2},{bytes:F2},{g0},{g1},{g2},{parents},{children}");
            }
        }
    }

    private static Item[] Build(ItemData[] data, int mode)
    {
        var c = mode == 0 ? null : InterningContext.CreateStrong();
        var result = new Item[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            var row = data[i];
            var p = row.Cost;
            if (mode == 2)
                result[i] = Item.CreateInterned(c!, row.Label, Price.CreateInterned(c!, p.Code, p.Amount, p.Bias));
            else
            {
                var item = Item.Create(row.Label, Price.Create(p.Code, p.Amount, p.Bias));
                result[i] = c?.Intern(item) ?? item;
            }
        }
        return result;
    }

    // One full catalog loaded four times while earlier snapshots remain live.
    public static void Reload()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var bytes = Catalog.Write(Enumerable.Range(0, N).Select(i => new ItemData
        {
            Label = "blue", Cost = new() { Code = " USD ", Amount = i, Bias = 0 }
        }).ToArray());
        string[] policies = ["normal", "scoped", "strong", "weak"];
        Console.WriteLine("phase,policy,round,ns_per_item,bytes_per_item,heap_bytes,parents,children");
        foreach (bool heap in new[] { false, true })
        for (int r = -2; r < (heap ? 3 : 8); r++)
        {
            foreach (var policy in policies) ReloadOne(bytes, policy, r, heap);
            Array.Reverse(policies);
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void ReloadOne(byte[] input, string policy, int round, bool heap)
    {
        var roots = new Item[4][];
        GC.Collect();
        GC.WaitForPendingFinalizers();
        long before = GC.GetTotalMemory(true);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        var shared = policy switch
        {
            "strong" => InterningContext.CreateStrong(),
            "weak" => InterningContext.CreateWeak(),
            _ => null
        };
        for (int i = 0; i < roots.Length; i++)
            roots[i] = policy == "normal" ? Catalog.Read(input)
                : Catalog.Restore(input, shared ?? InterningContext.CreateStrong());
        double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / (N * roots.Length);
        double bytes = (GC.GetAllocatedBytesForCurrentThread() - allocated) / (double)(N * roots.Length);
        long retained = heap ? GC.GetTotalMemory(true) - before : 0;
        var parents = new HashSet<Item>(ReferenceEqualityComparer.Instance);
        var children = new HashSet<Price>(ReferenceEqualityComparer.Instance);
        foreach (var batch in roots)
        {
            That(batch.Length == N);
            for (int i = 0; i < N; i++)
            {
                var item = batch[i];
                That(item.Cost.Amount == i && item.Cost.Code == "USD" && item.Cost.Bias == 0 && item.Label == "blue");
                parents.Add(item);
                children.Add(item.Cost);
            }
        }
        int expected = shared == null ? roots.Length * N : N;
        That(parents.Count == expected && children.Count == expected);
        GC.KeepAlive(shared);
        GC.KeepAlive(roots);
        if (round >= 0)
            Console.WriteLine($"{(heap ? "heap" : "time")},{policy},{round},{(heap ? "" : ns.ToString("F2"))},{(heap ? "" : bytes.ToString("F2"))},{(heap ? retained.ToString() : "")},{parents.Count},{children.Count}");
    }
}
