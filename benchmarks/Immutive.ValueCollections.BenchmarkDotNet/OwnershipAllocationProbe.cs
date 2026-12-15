using System.Runtime.InteropServices;
using System.Text.Json;

namespace Immutive.ValueCollections.Benchmarks;

/// <summary>Measures wrapper allocation with distinct preallocated inputs; it intentionally reports no timings.</summary>
internal static class OwnershipAllocationProbe
{
    private const int BatchSize = 64;
    private const int Rounds = 5;

    internal static void Run()
    {
        var results = new List<object>();
        foreach (int size in new[] { 32, 4096 })
            foreach (string implementation in new[] { "Array", "HashSet", "Dictionary" })
                foreach (bool move in new[] { false, true })
                {
                    int[] input = Inputs.Items(size);
                    KeyValuePair<int, int>[] pairs = Inputs.Pairs(size);
                    _ = Sample(implementation, move, input, pairs); // Warm the exact path before recording allocations.
                    var allocated = new long[Rounds];
                    for (int round = 0; round < Rounds; round++)
                        allocated[round] = Sample(implementation, move, input, pairs);
                    long[] ordered = allocated.OrderBy(value => value).ToArray();
                    results.Add(new
                    {
                        implementation,
                        path = move ? "UnsafeMoveFrom" : "CopyConstructor",
                        n = size,
                        batchSize = BatchSize,
                        rounds = Rounds,
                        medianBytesPerWrapper = (double)ordered[Rounds / 2] / BatchSize,
                        minBytesPerWrapper = (double)ordered[0] / BatchSize,
                        maxBytesPerWrapper = (double)ordered[Rounds - 1] / BatchSize,
                        allocatedBytesPerBatch = allocated
                    });
                }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            experiment = "Wrapper-only managed allocation using fresh exclusively owned BCL buffers",
            runtime = RuntimeInformation.FrameworkDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            seed = Inputs.Seed,
            includes = "Value wrapper, copied collection storage or source-variable empty replacement; one wrapper per distinct source",
            excludes = "Source allocation/population, result root arrays, JIT, native memory; no timing or retained-memory claim",
            limits = "UnsafeMoveFrom is called once for each fresh source. All aliases are discarded before transfer and never used afterward. End-to-end BDN construction includes source construction separately.",
            results
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static long Sample(string implementation, bool move, int[] input, KeyValuePair<int, int>[] pairs)
    {
        var sources = new object?[BatchSize];
        var snapshots = new object[BatchSize];
        for (int i = 0; i < sources.Length; i++)
            sources[i] = CreateSource(implementation, input, pairs);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < sources.Length; i++)
        {
            object source = sources[i]!;
            sources[i] = null; // Drop the saved alias before transferring ownership.
            snapshots[i] = Wrap(implementation, move, source);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        foreach (object snapshot in snapshots)
        {
            int count = snapshot switch
            {
                ValueArray<int> array => array.Count,
                ValueHashSet<int> set => set.Count,
                ValueHashDictionary<int, int> dictionary => dictionary.Count,
                _ => throw new InvalidOperationException("Unexpected ownership probe result.")
            };
            if (count != input.Length) throw new InvalidOperationException("Ownership probe lost collection contents.");
        }
        GC.KeepAlive(snapshots);
        return allocated;
    }

    private static object CreateSource(string implementation, int[] input, KeyValuePair<int, int>[] pairs)
        => implementation switch
        {
            "Array" => (int[])input.Clone(),
            "HashSet" => new HashSet<int>(input),
            "Dictionary" => new Dictionary<int, int>(pairs),
            _ => throw new ArgumentOutOfRangeException(nameof(implementation))
        };

    private static object Wrap(string implementation, bool move, object source)
    {
        switch (implementation)
        {
            case "Array":
                var array = (int[])source;
                return move ? ValueArray<int>.UnsafeMoveFrom(ref array) : new ValueArray<int>(array);
            case "HashSet":
                var set = (HashSet<int>)source;
                return move ? ValueHashSet<int>.UnsafeMoveFrom(ref set) : new ValueHashSet<int>(set);
            case "Dictionary":
                var dictionary = (Dictionary<int, int>)source;
                return move ? ValueHashDictionary<int, int>.UnsafeMoveFrom(ref dictionary) : new ValueHashDictionary<int, int>(dictionary);
            default:
                throw new ArgumentOutOfRangeException(nameof(implementation));
        }
    }
}
