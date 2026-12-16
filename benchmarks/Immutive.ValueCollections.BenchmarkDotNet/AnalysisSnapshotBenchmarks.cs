using BenchmarkDotNet.Attributes;
using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Immutive.ValueCollections.Benchmarks;

internal sealed record AnalysisPeak(decimal RetentionTime, decimal Area);

// Payloads and keys are prebuilt, so measurements primarily describe storage
// and snapshot costs, not generation of chromatography data.
internal sealed class AnalysisWorkload
{
    private readonly KeyValuePair<string, AnalysisPeak>[] input;
    private readonly KeyValuePair<string, AnalysisPeak>[] edits;
    internal static readonly StringComparer Policy = StringComparer.OrdinalIgnoreCase;

    internal AnalysisWorkload(int size, int updates)
    {
        input = Enumerable.Range(0, size).Select(i =>
            new KeyValuePair<string, AnalysisPeak>("Peak-" + i.ToString("D6", CultureInfo.InvariantCulture),
                new AnalysisPeak(i / 100m, i + 100m))).ToArray();
        edits = Enumerable.Range(0, updates).Select(i =>
        {
            var pair = input[i % size];
            return new KeyValuePair<string, AnalysisPeak>(pair.Key.ToLowerInvariant(),
                pair.Value with { Area = -i - 1 });
        }).ToArray();
    }

    internal IValueDictionary<string, AnalysisPeak> Start(bool persistent) => persistent
        ? new ValueDictionary<string, AnalysisPeak>(input, Policy)
        : new ValueHashDictionary<string, AnalysisPeak>(input, Policy);

    internal ImmutableDictionary<string, AnalysisPeak> StandardStart() => input.ToImmutableDictionary(Policy);

    internal IValueDictionary<string, AnalysisPeak> Update(IValueDictionary<string, AnalysisPeak> value, bool builder, bool persistent)
    {
        if (builder)
        {
            var edit = new ValueDictionaryBuilder<string, AnalysisPeak>(value,
                persistent ? ValueDictionaryStorage.PersistentHash : ValueDictionaryStorage.Hash);
            foreach (var pair in edits) edit[pair.Key] = pair.Value;
            return edit.Build();
        }
        foreach (var pair in edits) value = value.SetItem(pair.Key, pair.Value);
        return value;
    }

    internal ImmutableDictionary<string, AnalysisPeak> StandardUpdate(ImmutableDictionary<string, AnalysisPeak> value)
    {
        foreach (var pair in edits) value = value.SetItem(pair.Key, pair.Value);
        return value;
    }

    internal void Verify()
    {
        var old = Start(true);
        var hash = Start(false);
        var expected = StandardUpdate(StandardStart());
        foreach (bool persistent in new[] { true, false })
        foreach (bool builder in new[] { true, false })
        {
            var actual = Update(persistent ? old : hash, builder, persistent);
            if (actual.Count != expected.Count || !ReferenceEquals(actual.KeyComparer, Policy) ||
                !expected.All(p => actual.TryGetValue(p.Key, out var v) && v.Equals(p.Value)) ||
                !input.All(p => old[p.Key].Equals(p.Value) && hash[p.Key].Equals(p.Value)))
                throw new InvalidOperationException("Analysis update contract failed.");
        }
        if (!Update(old, false, true).Equals(Update(hash, true, false)))
            throw new InvalidOperationException("Analysis storage equality failed.");
    }

    internal object[] Retain(bool persistent, bool all)
    {
        var roots = new object[all ? edits.Length + 1 : 1];
        var value = Start(persistent);
        roots[0] = value;
        for (int i = 0; i < edits.Length; i++)
        {
            var pair = edits[i];
            value = value.SetItem(pair.Key, pair.Value);
            roots[all ? i + 1 : 0] = value;
        }
        return roots;
    }
}

[MemoryDiagnoser]
public class AnalysisSnapshotBenchmarks
{
    [Params(128, 4096)] public int Size { get; set; }
    [Params(1, 16)] public int Updates { get; set; }
    private AnalysisWorkload workload = null!;
    private IValueDictionary<string, AnalysisPeak> persistent = null!, hash = null!;
    private ImmutableDictionary<string, AnalysisPeak> standard = null!;

    [GlobalSetup]
    public void Setup()
    {
        workload = new(Size, Updates);
        workload.Verify();
        persistent = workload.Start(true);
        hash = workload.Start(false);
        standard = workload.StandardStart();
    }

    [Benchmark(Baseline = true)] public object BclPersistent() => workload.StandardUpdate(standard);
    [Benchmark] public object ValuePersistent() => workload.Update(persistent, false, true);
    [Benchmark] public object ValueHash() => workload.Update(hash, false, false);
    [Benchmark] public object PersistentBuilder() => workload.Update(persistent, true, true);
    [Benchmark] public object HashBuilder() => workload.Update(hash, true, false);
}

internal static class AnalysisRetention
{
    private static object[]? retained;

    internal static void Run(string[] args)
    {
        if (args.Length != 3 || args[1] is not ("persistent" or "hash") || args[2] is not ("latest" or "all"))
            throw new ArgumentException("Use --analysis-retained persistent|hash latest|all.");
        bool persistent = args[1] == "persistent", all = args[2] == "all";
        const int size = 4096, updates = 64, rounds = 5;
        var workload = new AnalysisWorkload(size, updates);
        workload.Verify();
        retained = workload.Retain(persistent, all);
        retained = null;
        var samples = new long[rounds];
        var allocated = new long[rounds];
        for (int i = 0; i < rounds; i++)
        {
            long before = GC.GetTotalMemory(true);
            long start = GC.GetAllocatedBytesForCurrentThread();
            retained = Create(workload, persistent, all);
            allocated[i] = GC.GetAllocatedBytesForCurrentThread() - start;
            samples[i] = GC.GetTotalMemory(true) - before;
            GC.KeepAlive(retained);
            retained = null;
        }
        GC.KeepAlive(workload);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            runtime = RuntimeInformation.FrameworkDescription,
            storage = args[1], keep = args[2], size, updates, rounds,
            snapshotsRetained = all ? updates + 1 : 1,
            medianLiveManagedBytesDelta = samples.Order().ElementAt(rounds / 2),
            samples, allocated,
            limits = "Prebuilt keys and peak records excluded. Live managed heap delta after forced GC is not peak memory."
        }));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object[] Create(AnalysisWorkload workload, bool persistent, bool all)
        => workload.Retain(persistent, all);
}
