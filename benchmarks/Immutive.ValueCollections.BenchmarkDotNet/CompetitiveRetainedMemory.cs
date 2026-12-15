using System.Globalization;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Immutive.ValueCollections.Benchmarks;

internal static class CompetitiveRetainedMemory
{
    private static object[]? retained;

    public static void Run(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 1; i < args.Length; i += 2)
            if (i + 1 >= args.Length || !options.TryAdd(args[i], args[i + 1]))
                throw new ArgumentException("Expected unique --name value options.");
        string[] allowed = ["--implementation", "--keep", "--size", "--updates", "--rounds"];
        if (options.Keys.Any(key => !allowed.Contains(key))) throw new ArgumentException("Unknown retention option.");
        string Get(string key, string fallback) => options.GetValueOrDefault(key, fallback);
        string implementation = Get("--implementation", "ValuePersistent");
        string keep = Get("--keep", "all");
        if (!CompetitiveDictionaryChecks.Implementations.Contains(implementation) || keep is not ("latest" or "all"))
            throw new ArgumentException("Choose a documented implementation and latest/all.");
        int n = int.Parse(Get("--size", "4096"), CultureInfo.InvariantCulture);
        int updates = int.Parse(Get("--updates", "64"), CultureInfo.InvariantCulture);
        int rounds = int.Parse(Get("--rounds", "5"), CultureInfo.InvariantCulture);
        if (n < 1 || updates < 1 || rounds < 1) throw new ArgumentException("Size, updates and rounds must be positive.");
        var input = Inputs.Pairs(n);
        bool all = keep == "all";

        // Initialize code, equality policies, and frozen layouts outside samples.
        retained = CompetitiveDictionaryChecks.CreateRoots(implementation, input, all, updates);
        retained = null;
        var samples = new Sample[rounds];
        for (int round = 0; round < rounds; round++)
        {
            long before = GC.GetTotalMemory(forceFullCollection: true);
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            retained = CompetitiveDictionaryChecks.CreateRoots(implementation, input, all, updates);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            long liveDelta = GC.GetTotalMemory(forceFullCollection: true) - before;
            GC.KeepAlive(retained);
            retained = null;
            samples[round] = new(liveDelta, allocated);
        }
        GC.KeepAlive(input);
        var ordered = samples.Select(sample => sample.LiveManagedBytesDelta).Order().ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            experiment = "competitive dictionary snapshots; managed heap estimate after forced GC",
            runtime = RuntimeInformation.FrameworkDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            os = RuntimeInformation.OSDescription,
            processorCount = Environment.ProcessorCount,
            serverGC = GCSettings.IsServerGC,
            seed = Inputs.Seed,
            implementation, keep, n, updates, rounds,
            snapshotsRetained = all ? updates + 1 : 1,
            medianLiveManagedBytesDelta = ordered[ordered.Length / 2],
            minLiveManagedBytesDelta = ordered[0],
            maxLiveManagedBytesDelta = ordered[^1],
            samples,
            limits = "Includes collection storage and root arrays, excludes prebuilt input, native/JIT memory and fragmentation. Not peak memory. Keep raw noisy or negative deltas. Allocations include discarded intermediate snapshots."
        }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }

    private sealed record Sample(long LiveManagedBytesDelta, long AllocatedBytes);
}
