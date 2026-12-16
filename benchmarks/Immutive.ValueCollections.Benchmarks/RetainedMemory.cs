using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Immutive.ValueCollections.Benchmarks;

internal static class RetainedMemory
{
    // The root survives the forced collection independently of JIT local liveness.
    private static object[]? retained;

    public static void Run(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 1; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length || !options.TryAdd(args[i], args[i + 1]))
                throw new ArgumentException("Expected unique --name value options.");
        }
        string[] allowed = ["--storage", "--implementation", "--keep", "--size", "--updates", "--rounds"];
        if (options.Keys.Any(key => !allowed.Contains(key))) throw new ArgumentException("Unknown retained-memory option.");
        string Get(string key, string fallback) => options.GetValueOrDefault(key, fallback);
        string storageName = Get("--storage", "PersistentHash");
        bool ordered = storageName == "Ordered";
        var storage = ordered ? default : Enum.Parse<ValueDictionaryStorage>(storageName);
        if (!Enum.IsDefined(storage)) throw new ArgumentException("Invalid storage.");
        string implementation = Get("--implementation", "Value");
        string keep = Get("--keep", "all");
        if (implementation is not ("Standard" or "Value") || keep is not ("latest" or "all"))
            throw new ArgumentException("Use Standard/Value and latest/all.");
        int n = int.Parse(Get("--size", "4096"), System.Globalization.CultureInfo.InvariantCulture);
        int updates = int.Parse(Get("--updates", "64"), System.Globalization.CultureInfo.InvariantCulture);
        int rounds = int.Parse(Get("--rounds", "5"), System.Globalization.CultureInfo.InvariantCulture);
        if (n < 1 || updates < 1 || rounds < 1) throw new ArgumentException("Size, updates and rounds must be positive.");
        var input = Inputs.Pairs(n);
        bool value = implementation == "Value", all = keep == "all";

        // Initialize code, comparer caches and native frozen layouts before taking
        // a baseline. No measurement from this warm-up is reported.
        retained = CreateRoots(input, storage, ordered, value, all, updates);
        retained = null;
        var samples = new Sample[rounds];
        for (int round = 0; round < rounds; round++)
        {
            long before = GC.GetTotalMemory(forceFullCollection: true);
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            retained = CreateRoots(input, storage, ordered, value, all, updates);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            long liveDelta = GC.GetTotalMemory(forceFullCollection: true) - before;
            GC.KeepAlive(retained);
            retained = null;
            samples[round] = new(liveDelta, allocated);
        }
        GC.KeepAlive(input);
        var sorted = samples.Select(x => x.LiveManagedBytesDelta).Order().ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            experiment = "retained dictionary snapshots; managed heap estimate after forced GC",
            runtime = RuntimeInformation.FrameworkDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            os = RuntimeInformation.OSDescription,
            processorCount = Environment.ProcessorCount,
            serverGC = GCSettings.IsServerGC,
            seed = Inputs.Seed,
            storage = ordered ? "Ordered" : storage.ToString(), implementation, keep, n, updates, rounds,
            snapshotsRetained = all ? updates + 1 : 1,
            medianLiveManagedBytesDelta = sorted[sorted.Length / 2],
            minLiveManagedBytesDelta = sorted[0],
            maxLiveManagedBytesDelta = sorted[^1],
            samples,
            limits = "Estimates include collection storage and root arrays. They exclude prebuilt int input, native/JIT memory and fragmentation; are not peak memory; and can be noisy or negative. Allocation counts include discarded intermediate snapshots."
        }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object[] CreateRoots(KeyValuePair<int, int>[] input, ValueDictionaryStorage storage,
        bool ordered, bool useValue, bool keepAll, int updates)
    {
        if (ordered) return CreateOrderedRoots(input, useValue, keepAll, updates);
        var roots = new object[keepAll ? updates + 1 : 1];
        if (storage == ValueDictionaryStorage.SortedArray && useValue)
        {
            var builder = new ValueDictionaryBuilder<int, int>(input, storage);
            roots[0] = builder.Build();
            for (int i = 0; i < updates; i++)
            {
                builder[input[i % input.Length].Key] = -i - 1;
                roots[keepAll ? i + 1 : 0] = builder.Build();
            }
            return roots;
        }
        if (useValue)
        {
            var current = DictionaryWorkload.CreateValue(input, storage);
            roots[0] = current;
            for (int i = 0; i < updates; i++)
            {
                current = current.SetItem(input[i % input.Length].Key, -i - 1);
                roots[keepAll ? i + 1 : 0] = current;
            }
        }
        else
        {
            var current = DictionaryWorkload.CreateStandard(input, storage);
            roots[0] = current;
            for (int i = 0; i < updates; i++)
            {
                current = DictionaryWorkload.StandardSetItem(current, storage, input[i % input.Length].Key, -i - 1);
                roots[keepAll ? i + 1 : 0] = current;
            }
        }
        return roots;
    }

    private static object[] CreateOrderedRoots(KeyValuePair<int, int>[] input,
        bool useValue, bool keepAll, int updates)
    {
        var roots = new object[keepAll ? updates + 1 : 1];
        if (useValue)
        {
            var current = new ValueOrderedDictionary<int, int>(input);
            roots[0] = current;
            for (int i = 0; i < updates; i++)
            {
                current = current.SetItem(input[i % input.Length].Key, -i - 1);
                roots[keepAll ? i + 1 : 0] = current;
            }
        }
        else
        {
            var current = new OrderedDictionary<int, int>(input);
            roots[0] = current;
            for (int i = 0; i < updates; i++)
            {
                current = new OrderedDictionary<int, int>(current);
                current[input[i % input.Length].Key] = -i - 1;
                roots[keepAll ? i + 1 : 0] = current;
            }
        }
        return roots;
    }

    private sealed record Sample(long LiveManagedBytesDelta, long AllocatedBytes);
}
