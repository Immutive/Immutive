using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using static Selective.Workload;

namespace Selective;

internal static class Benchmark
{
    private const int Rounds = 21;
    private readonly record struct Plan(Policy Mode, int Minimum = 0, IndexKind Index = IndexKind.Sample);
    private readonly record struct Timing(double Ns, long Allocated, int Gen0, int Gen1, int Gen2);
    private readonly record struct Retention(long All, long Tail, int Objects, int Entries, long SavedBytes);

    private static IEnumerable<Plan> Plans(Workload w)
    {
        yield return new(Policy.Copy);
        yield return new(Policy.Strong);
        yield return new(Policy.Weak);
        yield return new(Policy.Bcl);
        foreach (int cutoff in w.Size == 0 ? new[] { 256, 1024, 4096, 16384, 65536 } : new[] { 256 })
        {
            yield return new(Policy.Size, cutoff);
            yield return new(Policy.Repeat, cutoff);
            yield return new(Policy.Adaptive, cutoff);
            yield return new(Policy.Bounded, cutoff);
        }
        yield return new(Policy.Bcl, 0, IndexKind.Full);
        yield return new(Policy.Strong, 0, IndexKind.Full);
        yield return new(Policy.Adaptive, 256, IndexKind.Full);
    }

    internal static void Run(string path, bool repeat = false)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using var csv = new StreamWriter(path);
        csv.WriteLine("case,bytes,n,distinct,payload,mode,minimum,index,ns,p95ns,alloc,live,tail,objects,entries,savedPayload,gc0,gc1,gc2,nsByRound");
        foreach (var w in Cases().Where(w => !repeat || w.Name is "shuffle" or "large-hot" or "large-rare"))
        {
            var plans = Plans(w).Where(p => !repeat || (p.Index == IndexKind.Sample
                && p.Mode is Policy.Copy or Policy.Bcl or Policy.Adaptive or Policy.Bounded
                && (w.Size != 0 || p.Minimum is 0 or 4096))).ToArray();
            int distinct = w.Input.Select(x => x.Id).Distinct().Count();
            long payload = w.Input.Sum(x => (long)x.Payload.Length);
            var timings = plans.ToDictionary(p => p, _ => new List<Timing>());
            foreach (var p in plans) Time(p, w.Input);
            var random = new Random(5489);
            var order = plans.ToArray();
            for (int round = 0; round < Rounds; round++)
            {
                random.Shuffle(order);
                foreach (var p in order)
                {
                    GC.Collect();
                    timings[p].Add(Time(p, w.Input));
                }
            }
            foreach (var p in plans)
            {
                var data = timings[p];
                var t = data.Select(t => t.Ns).Order().ToArray();
                var live = Enumerable.Range(0, 3).Select(_ => Retained(p, w.Input, distinct)).ToArray();
                if (live.Any(r => r.Objects != live[0].Objects || r.Entries != live[0].Entries))
                    throw new InvalidOperationException("unexpected nondeterminism within process");
                string index = p.Mode == Policy.Copy ? "None" : p.Index.ToString();
                csv.WriteLine($"{w.Name},{w.Size},{w.Input.Length},{distinct},{payload},{p.Mode},{p.Minimum},{index},"
                    + $"{t[Rounds/2]:F2},{t[(int)Math.Ceiling(0.95 * Rounds) - 1]:F2},{data.Select(t => t.Allocated).Order().ElementAt(Rounds/2)},"
                    + $"{live.Select(r => r.All).Order().ElementAt(1)},{live.Select(r => r.Tail).Order().ElementAt(1)},"
                    + $"{live[0].Objects},{live[0].Entries},{live[0].SavedBytes},"
                    + $"{data.Sum(t => t.Gen0)},{data.Sum(t => t.Gen1)},{data.Sum(t => t.Gen2)},"
                    + string.Join('|', data.Select(t => t.Ns.ToString("F2"))));
            }
            csv.Flush();
            Console.Error.WriteLine($"checked {w.Name} {w.Size} {distinct}/{w.Input.Length}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Timing Time(Plan p, Row[] rows)
    {
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long start = GC.GetAllocatedBytesForCurrentThread();
        long t = Stopwatch.GetTimestamp();
        var (store, results) = Build(p, rows);
        long elapsed = Stopwatch.GetTimestamp() - t;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        GC.KeepAlive(results);
        GC.KeepAlive(store);
        return new(1e9 * elapsed / Stopwatch.Frequency / rows.Length, bytes,
            GC.CollectionCount(0) - g0, GC.CollectionCount(1) - g1, GC.CollectionCount(2) - g2);
    }

    private static (Store, Asset[]) Build(Plan p, Row[] rows)
    {
        var store = new Store(p.Mode, p.Minimum, p.Index);
        var results = new Asset[rows.Length];
        for (int i = 0; i < rows.Length; i++)
            results[i] = store.Read(Checks.Common, rows[i].Payload);
        return (store, results);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Retention Retained(Plan p, Row[] rows, int distinct)
    {
        // A previous ConditionalWeakTable can need an extra collection after
        // finalization. Drain it before measuring a fresh context's heap delta.
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        long baseline = GC.GetTotalMemory(true);
        var (store, results) = Build(p, rows);
        long all = GC.GetTotalMemory(true) - baseline;
        var (objects, saved) = Verify(rows, results);
        if (objects < distinct || (p.Mode == Policy.Copy && objects != rows.Length)
            || (p.Mode is Policy.Strong or Policy.Weak or Policy.Bcl && objects != distinct))
            throw new InvalidOperationException("unexpected sharing");
        int entries = store.Count;
        Array.Clear(results, 0, rows.Length - rows.Length / 16);
        long tail = GC.GetTotalMemory(true) - baseline;
        GC.KeepAlive(store);
        GC.KeepAlive(results);
        GC.KeepAlive(rows);
        return new(all, tail, objects, entries, saved);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (int Objects, long Saved) Verify(Row[] rows, Asset[] results)
    {
        var seen = new Dictionary<Asset, int>(ReferenceEqualityComparer.Instance);
        long saved = 0;
        for (int i = 0; i < results.Length; i++)
        {
            var row = rows[i];
            Checks.Verify(results[i], Checks.Common, row.Payload);
            if (seen.TryAdd(results[i], row.Id)) continue;
            if (seen[results[i]] != row.Id) throw new InvalidOperationException("cross-key sharing");
            saved += row.Payload.Length;
        }
        return (seen.Count, saved);
    }
}
