using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BadeendDictionary = Badeend.ValueCollections.ValueDictionary<int, int>;
using BadeendDictionaryFactory = Badeend.ValueCollections.ValueDictionary;
using ImToolsDictionary = ImTools.ImHashMap<int, int>;
using TreesDictionary = TunnelVisionLabs.Collections.Trees.Immutable.ImmutableTreeDictionary<int, int>;

namespace Immutive.ValueCollections.Benchmarks;

// Fixed size keeps the five-operation, seven-implementation family at 35 cases, plus two focused frozen edit paths.
// Every lookup/enumeration calls the concrete collection API. The older BCL/value
// families intentionally measure common read-only-interface dispatch instead.
[MemoryDiagnoser, GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public class CompetitiveDictionaryBenchmarks
{
    internal CompetitiveDictionaryWorkload Workload { get; private set; } = null!;

    private ValueFrozenDictionary<int, int> frozen = null!;

    [GlobalSetup]
    public void Setup()
    {
        Workload = new();
        frozen = new(Workload.Input);
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Construct")]
    public ImmutableDictionary<int, int> BclImmutableConstruct() => Workload.Input.ToImmutableDictionary();

    [Benchmark, BenchmarkCategory("Construct")]
    public FrozenDictionary<int, int> BclFrozenConstruct() => Workload.Input.ToFrozenDictionary();

    [Benchmark, BenchmarkCategory("Construct")]
    public ValueDictionary<int, int> ValuePersistentConstruct() => new(Workload.Input);

    [Benchmark, BenchmarkCategory("Construct")]
    public ValueHashDictionary<int, int> ValueHashConstruct() => new(Workload.Input);

    [Benchmark, BenchmarkCategory("Construct")]
    public BadeendDictionary BadeendConstruct() =>
        BadeendDictionaryFactory.Create<int, int>(Workload.Input.AsSpan());

    [Benchmark, BenchmarkCategory("Construct")]
    public ImToolsDictionary ImToolsConstruct() => CompetitiveDictionaryOperations.CreateImTools(Workload.Input);

    [Benchmark, BenchmarkCategory("Construct")]
    public TreesDictionary TreesConstruct() =>
        TunnelVisionLabs.Collections.Trees.Immutable.ImmutableTreeDictionary.CreateRange(Workload.Input);

    [Benchmark(Baseline = true, OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int BclImmutableMixedLookup()
    {
        int sum = 0;
        foreach (int key in Workload.Probes)
            if (Workload.BclImmutable.TryGetValue(key, out int value)) sum = unchecked(sum + value);
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int BclFrozenMixedLookup()
    {
        int sum = 0;
        foreach (int key in Workload.Probes)
            if (Workload.BclFrozen.TryGetValue(key, out int value)) sum = unchecked(sum + value);
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int ValuePersistentMixedLookup()
    {
        int sum = 0;
        foreach (int key in Workload.Probes)
            if (Workload.ValuePersistent.TryGetValue(key, out int value)) sum = unchecked(sum + value);
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int ValueHashMixedLookup()
    {
        int sum = 0;
        foreach (int key in Workload.Probes)
            if (Workload.ValueHash.TryGetValue(key, out int value)) sum = unchecked(sum + value);
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int BadeendMixedLookup()
    {
        int sum = 0;
        foreach (int key in Workload.Probes)
            if (Workload.Badeend.TryGetValue(key, out int value)) sum = unchecked(sum + value);
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int ImToolsMixedLookup()
    {
        int sum = 0;
        foreach (int key in Workload.Probes)
            if (ImTools.ImHashMap.TryFind<int>(Workload.ImTools, key, out int value)) sum = unchecked(sum + value);
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int TreesMixedLookup()
    {
        int sum = 0;
        foreach (int key in Workload.Probes)
            if (Workload.Trees.TryGetValue(key, out int value)) sum = unchecked(sum + value);
        return sum;
    }

    [Benchmark(Baseline = true), BenchmarkCategory("FrozenEdit")]
    public ValueFrozenDictionary<int, int> FrozenViaHashSnapshot()
    {
        var edit = Workload.Edits[0];
        var hash = new ValueHashDictionary<int, int>(Workload.BclFrozen);
        return new(hash.SetItem(edit.Key, edit.Value));
    }

    [Benchmark, BenchmarkCategory("FrozenEdit")]
    public ValueFrozenDictionary<int, int> FrozenDirectSnapshot() =>
        frozen.SetItem(Workload.Edits[0].Key, Workload.Edits[0].Value);

    [Benchmark(Baseline = true), BenchmarkCategory("SingleUpdate")]
    public ImmutableDictionary<int, int> BclImmutableSnapshot() =>
        Workload.BclImmutable.SetItem(Workload.Edits[0].Key, Workload.Edits[0].Value);

    [Benchmark, BenchmarkCategory("SingleUpdate")]
    public FrozenDictionary<int, int> BclFrozenSnapshot() =>
        CompetitiveDictionaryOperations.SetItem(Workload.BclFrozen, Workload.Edits[0].Key, Workload.Edits[0].Value);

    [Benchmark, BenchmarkCategory("SingleUpdate")]
    public ValueDictionary<int, int> ValuePersistentSnapshot() =>
        Workload.ValuePersistent.SetItem(Workload.Edits[0].Key, Workload.Edits[0].Value);

    [Benchmark, BenchmarkCategory("SingleUpdate")]
    public ValueHashDictionary<int, int> ValueHashSnapshot() =>
        Workload.ValueHash.SetItem(Workload.Edits[0].Key, Workload.Edits[0].Value);

    [Benchmark, BenchmarkCategory("SingleUpdate")]
    public BadeendDictionary BadeendSnapshot() =>
        CompetitiveDictionaryOperations.SetItem(Workload.Badeend, Workload.Edits[0].Key, Workload.Edits[0].Value);

    [Benchmark, BenchmarkCategory("SingleUpdate")]
    public ImToolsDictionary ImToolsSnapshot() =>
        ImTools.ImHashMap.AddOrUpdate<int>(Workload.ImTools, Workload.Edits[0].Key, Workload.Edits[0].Value);

    [Benchmark, BenchmarkCategory("SingleUpdate")]
    public TreesDictionary TreesSnapshot() =>
        Workload.Trees.SetItem(Workload.Edits[0].Key, Workload.Edits[0].Value);

    [Benchmark(Baseline = true), BenchmarkCategory("Batch16")]
    public ImmutableDictionary<int, int> BclImmutableBatch()
    {
        var builder = Workload.BclImmutable.ToBuilder();
        foreach (var pair in Workload.Edits) builder[pair.Key] = pair.Value;
        return builder.ToImmutable();
    }

    [Benchmark, BenchmarkCategory("Batch16")]
    public FrozenDictionary<int, int> BclFrozenBatch()
    {
        var buffer = new Dictionary<int, int>(Workload.BclFrozen);
        foreach (var pair in Workload.Edits) buffer[pair.Key] = pair.Value;
        return buffer.ToFrozenDictionary();
    }

    [Benchmark, BenchmarkCategory("Batch16")]
    public IValueDictionary<int, int> ValuePersistentBatch()
    {
        var builder = Workload.ValuePersistent.ToBuilder();
        foreach (var pair in Workload.Edits) builder[pair.Key] = pair.Value;
        return builder.Build();
    }

    [Benchmark, BenchmarkCategory("Batch16")]
    public IValueDictionary<int, int> ValueHashBatch()
    {
        var builder = Workload.ValueHash.ToBuilder();
        foreach (var pair in Workload.Edits) builder[pair.Key] = pair.Value;
        return builder.Build();
    }

    // Terminal output: same edits and final snapshot as Badeend.Build.
    [Benchmark, BenchmarkCategory("Batch16")]
    public IValueDictionary<int, int> ValueHashMoveBatch()
    {
        var builder = Workload.ValueHash.ToBuilder();
        foreach (var pair in Workload.Edits) builder[pair.Key] = pair.Value;
        return builder.MoveToImmutable();
    }

    [Benchmark, BenchmarkCategory("Batch16")]
    public IValueDictionary<int, int> ValuePersistentMoveBatch()
    {
        var builder = Workload.ValuePersistent.ToBuilder();
        foreach (var pair in Workload.Edits) builder[pair.Key] = pair.Value;
        return builder.MoveToImmutable();
    }

    [Benchmark, BenchmarkCategory("Batch16")]
    public BadeendDictionary BadeendReusableBatch()
    {
        var builder = Workload.Badeend.ToBuilder();
        foreach (var pair in Workload.Edits) builder[pair.Key] = pair.Value;
        return builder.ToValueDictionary();
    }

    // Build finalizes Badeend's builder. Its reusable-builder snapshot method is
    // ToValueDictionary(), which copies mutable contents and has a different cost.
    [Benchmark, BenchmarkCategory("Batch16")]
    public BadeendDictionary BadeendBatch()
    {
        var builder = Workload.Badeend.ToBuilder();
        foreach (var pair in Workload.Edits) builder[pair.Key] = pair.Value;
        return builder.Build();
    }

    // ImTools has no equivalent reusable snapshot builder: this is a complete
    // batch of sixteen persistent updates, with only the final result returned.
    [Benchmark, BenchmarkCategory("Batch16")]
    public ImToolsDictionary ImToolsBatch()
    {
        var current = Workload.ImTools;
        foreach (var pair in Workload.Edits)
            current = ImTools.ImHashMap.AddOrUpdate<int>(current, pair.Key, pair.Value);
        return current;
    }

    [Benchmark, BenchmarkCategory("Batch16")]
    public TreesDictionary TreesBatch()
    {
        var builder = Workload.Trees.ToBuilder();
        foreach (var pair in Workload.Edits) builder[pair.Key] = pair.Value;
        return builder.ToImmutable();
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Enumerate")]
    public int BclImmutableEnumerate()
    {
        int sum = 0;
        foreach (var pair in Workload.BclImmutable) sum = unchecked(sum + pair.Value);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int BclFrozenEnumerate()
    {
        int sum = 0;
        foreach (var pair in Workload.BclFrozen) sum = unchecked(sum + pair.Value);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int ValuePersistentEnumerate()
    {
        int sum = 0;
        foreach (var pair in Workload.ValuePersistent) sum = unchecked(sum + pair.Value);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int ValueHashEnumerate()
    {
        int sum = 0;
        foreach (var pair in Workload.ValueHash) sum = unchecked(sum + pair.Value);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int BadeendEnumerate()
    {
        int sum = 0;
        foreach (var pair in Workload.Badeend) sum = unchecked(sum + pair.Value);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int ImToolsEnumerate()
    {
        int sum = 0;
        foreach (var pair in ImTools.ImHashMap.Enumerate<int>(Workload.ImTools)) sum = unchecked(sum + pair.Value);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int TreesEnumerate()
    {
        int sum = 0;
        foreach (var pair in Workload.Trees) sum = unchecked(sum + pair.Value);
        return sum;
    }
}

[MemoryDiagnoser]
public class CompetitiveDictionaryEqualityBenchmarks
{
    private CompetitiveDictionaryWorkload left = null!, right = null!;
    private ValueFrozenDictionary<int, int> frozenLeft = null!, frozenRight = null!;

    [GlobalSetup]
    public void Setup()
    {
        left = new();
        right = new();
        frozenLeft = new(left.Input);
        frozenRight = new(right.Input);
        if (!FrozenNativeEquals() || !FrozenSharedEquals())
            throw new InvalidOperationException("Frozen equality inputs differ.");
        // Independent construction excludes the reference-equality fast path.
        // Warm every comparison so all cases measure repeated equality.
        if (!BclImmutableContentEquals() || !BclGenericEquals() || !BclFrozenContentEquals() ||
            !ValuePersistentNativeEquals() || !ValueHashNativeEquals() || !ValueHashInterfaceEquals() || !BadeendNativeEquals() ||
            !ImToolsContentEquals() || !TreesContentEquals())
            throw new InvalidOperationException("Competitive dictionary equality inputs differ.");
    }

    [Benchmark(Baseline = true)]
    public bool BclImmutableContentEquals() => CompetitiveDictionaryOperations.ContentEquals(left.BclImmutable, right.BclImmutable);

    [Benchmark]
    public bool FrozenNativeEquals() => frozenLeft.Equals(frozenRight);

    [Benchmark]
    public bool FrozenSharedEquals() => ValueEquality.DictionaryEquals(frozenLeft, frozenRight);

    [Benchmark]
    public bool BclGenericEquals() => GenericEquals(left.BclImmutable, right.BclImmutable);

    private static bool GenericEquals<TKey, TValue>(ImmutableDictionary<TKey, TValue> a,
        ImmutableDictionary<TKey, TValue> b) where TKey : notnull
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Count != b.Count || !ReferenceEquals(a.KeyComparer, b.KeyComparer) ||
            !ReferenceEquals(a.ValueComparer, b.ValueComparer)) return false;
        var comparer = a.ValueComparer;
        foreach (var pair in a)
            if (!b.TryGetValue(pair.Key, out var value) || !comparer.Equals(pair.Value, value))
                return false;
        return true;
    }

    [Benchmark]
    public bool BclFrozenContentEquals() => CompetitiveDictionaryOperations.ContentEquals(left.BclFrozen, right.BclFrozen);

    [Benchmark]
    public bool ValuePersistentNativeEquals() => left.ValuePersistent.Equals(right.ValuePersistent);

    [Benchmark]
    public bool ValueHashNativeEquals() => left.ValueHash.Equals(right.ValueHash);

    [Benchmark]
    public bool ValueHashInterfaceEquals() => ValueEquality.DictionaryEquals(left.ValueHash, right.ValueHash);

    [Benchmark]
    public bool BadeendNativeEquals() => left.Badeend.Equals(right.Badeend);

    [Benchmark]
    public bool ImToolsContentEquals() => CompetitiveDictionaryOperations.ContentEquals(left.ImTools, right.ImTools);

    [Benchmark]
    public bool TreesContentEquals() => CompetitiveDictionaryOperations.ContentEquals(left.Trees, right.Trees);
}

internal sealed class CompetitiveDictionaryWorkload
{
    internal const int Count = 4096;

    internal CompetitiveDictionaryWorkload()
    {
        Input = Inputs.Pairs(Count);
        Probes = Inputs.Probes(Input.Select(pair => pair.Key).ToArray());
        Edits = Input.Take(Inputs.EditCount)
            .Select((pair, index) => new KeyValuePair<int, int>(pair.Key, -index - 1)).ToArray();
        BclImmutable = Input.ToImmutableDictionary();
        BclFrozen = Input.ToFrozenDictionary();
        ValuePersistent = new(Input);
        ValueHash = new(Input);
        Badeend = BadeendDictionaryFactory.Create<int, int>(Input.AsSpan());
        ImTools = CompetitiveDictionaryOperations.CreateImTools(Input);
        Trees = TunnelVisionLabs.Collections.Trees.Immutable.ImmutableTreeDictionary.CreateRange(Input);
    }

    internal KeyValuePair<int, int>[] Input { get; }
    internal int[] Probes { get; }
    internal KeyValuePair<int, int>[] Edits { get; }
    internal ImmutableDictionary<int, int> BclImmutable { get; }
    internal FrozenDictionary<int, int> BclFrozen { get; }
    internal ValueDictionary<int, int> ValuePersistent { get; }
    internal ValueHashDictionary<int, int> ValueHash { get; }
    internal BadeendDictionary Badeend { get; }
    internal ImToolsDictionary ImTools { get; }
    internal TreesDictionary Trees { get; }
}

internal static class CompetitiveDictionaryOperations
{
    internal static ImToolsDictionary CreateImTools(KeyValuePair<int, int>[] input)
    {
        var current = ImToolsDictionary.Empty;
        // ImTools 4.0.0 has separate int-key VEntry and generic-key KVEntry paths.
        // Explicit <int> keeps construction, updates, lookup and enumeration on
        // the int-key path; BuildUnchecked<K,V,E> constructs the other entry type.
        foreach (var pair in input)
            current = ImTools.ImHashMap.AddOrUpdate<int>(current, pair.Key, pair.Value);
        return current;
    }

    internal static FrozenDictionary<int, int> SetItem(FrozenDictionary<int, int> source, int key, int value)
    {
        var buffer = new Dictionary<int, int>(source);
        buffer[key] = value;
        return buffer.ToFrozenDictionary();
    }

    internal static BadeendDictionary SetItem(BadeendDictionary source, int key, int value) =>
        source.ToBuilder().SetItem(key, value).Build();

    internal static bool ContentEquals(ImmutableDictionary<int, int> left, ImmutableDictionary<int, int> right)
    {
        if (left.Count != right.Count) return false;
        foreach (var pair in left)
            if (!right.TryGetValue(pair.Key, out int value) || value != pair.Value) return false;
        return true;
    }

    internal static bool ContentEquals(FrozenDictionary<int, int> left, FrozenDictionary<int, int> right)
    {
        if (left.Count != right.Count) return false;
        foreach (var pair in left)
            if (!right.TryGetValue(pair.Key, out int value) || value != pair.Value) return false;
        return true;
    }

    internal static bool ContentEquals(ImToolsDictionary left, ImToolsDictionary right)
    {
        // Count() traverses the ImTools tree. Keep that native cost inside the
        // measured content comparison instead of substituting setup-time counts.
        if (left.Count() != right.Count()) return false;
        foreach (var pair in ImTools.ImHashMap.Enumerate<int>(left))
            if (!ImTools.ImHashMap.TryFind<int>(right, pair.Key, out int value) || value != pair.Value) return false;
        return true;
    }

    internal static bool ContentEquals(TreesDictionary left, TreesDictionary right)
    {
        if (left.Count != right.Count) return false;
        foreach (var pair in left)
            if (!right.TryGetValue(pair.Key, out int value) || value != pair.Value) return false;
        return true;
    }
}

public static class CompetitiveDictionaryChecks
{
    public static readonly string[] Implementations =
        ["BclImmutable", "BclFrozen", "ValuePersistent", "ValueHash", "Badeend", "ImTools", "Trees"];

    public static void Run()
    {
        var benchmarks = new CompetitiveDictionaryBenchmarks();
        benchmarks.Setup();
        var w = benchmarks.Workload;
        var expected = new Dictionary<int, int>(w.Input);
        var single = new Dictionary<int, int>(expected) { [w.Edits[0].Key] = w.Edits[0].Value };
        CheckContents(benchmarks.FrozenViaHashSnapshot(), single, "Frozen/via hash");
        CheckContents(benchmarks.FrozenDirectSnapshot(), single, "Frozen/direct");
        var batch = new Dictionary<int, int>(expected);
        foreach (var pair in w.Edits) batch[pair.Key] = pair.Value;
        CheckContents(benchmarks.ValueHashMoveBatch(), batch, "ValueHash/terminal batch");
        CheckContents(benchmarks.ValuePersistentMoveBatch(), batch, "ValuePersistent/terminal batch");
        CheckContents(benchmarks.BadeendReusableBatch(), batch, "Badeend/reusable batch");
        CheckContents(w.ValueHash, expected, "ValueHash/move source preserved");
        CheckContents(w.ValuePersistent, expected, "ValuePersistent/move source preserved");
        CheckContents(w.Badeend, expected, "Badeend/reusable source preserved");
        int expectedLookup = Inputs.SumLookups(expected, w.Probes);
        int expectedEnumeration = expected.Values.Aggregate(0, (sum, value) => unchecked(sum + value));

        (string Name, object Source, object Constructed, object Single, object Batch, int Lookup, int Enumeration)[] cases =
        [
            ("BclImmutable", w.BclImmutable, benchmarks.BclImmutableConstruct(), benchmarks.BclImmutableSnapshot(), benchmarks.BclImmutableBatch(), benchmarks.BclImmutableMixedLookup(), benchmarks.BclImmutableEnumerate()),
            ("BclFrozen", w.BclFrozen, benchmarks.BclFrozenConstruct(), benchmarks.BclFrozenSnapshot(), benchmarks.BclFrozenBatch(), benchmarks.BclFrozenMixedLookup(), benchmarks.BclFrozenEnumerate()),
            ("ValuePersistent", w.ValuePersistent, benchmarks.ValuePersistentConstruct(), benchmarks.ValuePersistentSnapshot(), benchmarks.ValuePersistentBatch(), benchmarks.ValuePersistentMixedLookup(), benchmarks.ValuePersistentEnumerate()),
            ("ValueHash", w.ValueHash, benchmarks.ValueHashConstruct(), benchmarks.ValueHashSnapshot(), benchmarks.ValueHashBatch(), benchmarks.ValueHashMixedLookup(), benchmarks.ValueHashEnumerate()),
            ("Badeend", w.Badeend, benchmarks.BadeendConstruct(), benchmarks.BadeendSnapshot(), benchmarks.BadeendBatch(), benchmarks.BadeendMixedLookup(), benchmarks.BadeendEnumerate()),
            ("ImTools", w.ImTools, benchmarks.ImToolsConstruct(), benchmarks.ImToolsSnapshot(), benchmarks.ImToolsBatch(), benchmarks.ImToolsMixedLookup(), benchmarks.ImToolsEnumerate()),
            ("Trees", w.Trees, benchmarks.TreesConstruct(), benchmarks.TreesSnapshot(), benchmarks.TreesBatch(), benchmarks.TreesMixedLookup(), benchmarks.TreesEnumerate()),
        ];

        foreach (var item in cases)
        {
            string context = "CompetitiveDictionary/" + item.Name;
            CheckContents(item.Source, expected, context + "/source");
            CheckContents(item.Constructed, expected, context + "/construct");
            CheckContents(item.Single, single, context + "/single update");
            CheckContents(item.Batch, batch, context + "/batch update");
            Check(item.Lookup == expectedLookup, context + "/lookup sum");
            Check(item.Enumeration == expectedEnumeration, context + "/enumeration sum");
            Check(!ReferenceEquals(item.Source, item.Constructed), context + "/independent construction");
            Check(Equal(item.Name, item.Source, item.Constructed), context + "/equal independent contents");
            Check(!Equal(item.Name, item.Source, item.Single), context + "/changed contents are unequal");
            int hits = 0;
            foreach (int key in w.Probes)
            {
                bool wanted = expected.TryGetValue(key, out int wantedValue);
                bool found = TryGetValue(item.Source, key, out int value);
                Check(wanted == found && (!found || wantedValue == value), context + "/hit/miss probe");
                if (found) hits++;
            }
            Check(hits == Inputs.ProbeCount / 2, context + "/half probes hit");

            var next = SetItem(item.Name, item.Single, w.Edits[1].Key, w.Edits[1].Value);
            var twoEdits = new Dictionary<int, int>(single) { [w.Edits[1].Key] = w.Edits[1].Value };
            CheckContents(next, twoEdits, context + "/successive snapshot");
            CheckContents(item.Single, single, context + "/previous snapshot preserved");
            CheckContents(item.Source, expected, context + "/original snapshot preserved");

            CheckRetainedRoots(item.Name, w.Input, keepAll: false);
            CheckRetainedRoots(item.Name, w.Input, keepAll: true);
        }

        CheckBuilderSnapshots(w, expected, single);
        var equality = new CompetitiveDictionaryEqualityBenchmarks();
        equality.Setup();
        Check(equality.BclImmutableContentEquals() && equality.BclFrozenContentEquals() &&
            equality.ValuePersistentNativeEquals() && equality.ValueHashNativeEquals() && equality.BadeendNativeEquals() &&
            equality.ImToolsContentEquals() && equality.TreesContentEquals(), "CompetitiveDictionary/measured equality methods");
        Console.WriteLine($"Competitive dictionary smoke passed: {cases.Length} implementations; seed={Inputs.Seed}. No timing assertions.");
    }

    // The caller owns the static root and forces GC outside this non-inlined
    // method, so the latest-only experiment does not retain previous locals.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static object[] CreateRoots(string implementation, KeyValuePair<int, int>[] input, bool keepAll, int updates)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length == 0) throw new ArgumentException("Retention input must not be empty.", nameof(input));
        if (updates < 0) throw new ArgumentOutOfRangeException(nameof(updates));
        object current = implementation switch
        {
            "BclImmutable" => input.ToImmutableDictionary(),
            "BclFrozen" => input.ToFrozenDictionary(),
            "ValuePersistent" => new ValueDictionary<int, int>(input),
            "ValueHash" => new ValueHashDictionary<int, int>(input),
            "Badeend" => BadeendDictionaryFactory.Create<int, int>(input.AsSpan()),
            "ImTools" => CompetitiveDictionaryOperations.CreateImTools(input),
            "Trees" => TunnelVisionLabs.Collections.Trees.Immutable.ImmutableTreeDictionary.CreateRange(input),
            _ => throw new ArgumentException("Unknown competitive dictionary implementation.", nameof(implementation))
        };
        var roots = new object[keepAll ? checked(updates + 1) : 1];
        roots[0] = current;
        for (int i = 0; i < updates; i++)
        {
            current = SetItem(implementation, current, input[i % input.Length].Key, -i - 1);
            roots[keepAll ? i + 1 : 0] = current;
        }
        return roots;
    }

    private static object SetItem(string implementation, object source, int key, int value) => implementation switch
    {
        "BclImmutable" => ((ImmutableDictionary<int, int>)source).SetItem(key, value),
        "BclFrozen" => CompetitiveDictionaryOperations.SetItem((FrozenDictionary<int, int>)source, key, value),
        "ValuePersistent" => ((ValueDictionary<int, int>)source).SetItem(key, value),
        "ValueHash" => ((ValueHashDictionary<int, int>)source).SetItem(key, value),
        "Badeend" => CompetitiveDictionaryOperations.SetItem((BadeendDictionary)source, key, value),
        "ImTools" => ImTools.ImHashMap.AddOrUpdate<int>((ImToolsDictionary)source, key, value),
        "Trees" => ((TreesDictionary)source).SetItem(key, value),
        _ => throw new ArgumentException("Unknown competitive dictionary implementation.", nameof(implementation))
    };

    private static bool Equal(string implementation, object left, object right) => implementation switch
    {
        "BclImmutable" => CompetitiveDictionaryOperations.ContentEquals((ImmutableDictionary<int, int>)left, (ImmutableDictionary<int, int>)right),
        "BclFrozen" => CompetitiveDictionaryOperations.ContentEquals((FrozenDictionary<int, int>)left, (FrozenDictionary<int, int>)right),
        "ValuePersistent" => ((ValueDictionary<int, int>)left).Equals((ValueDictionary<int, int>)right),
        "ValueHash" => ((ValueHashDictionary<int, int>)left).Equals((ValueHashDictionary<int, int>)right),
        "Badeend" => ((BadeendDictionary)left).Equals((BadeendDictionary)right),
        "ImTools" => CompetitiveDictionaryOperations.ContentEquals((ImToolsDictionary)left, (ImToolsDictionary)right),
        "Trees" => CompetitiveDictionaryOperations.ContentEquals((TreesDictionary)left, (TreesDictionary)right),
        _ => throw new ArgumentException("Unknown competitive dictionary implementation.", nameof(implementation))
    };

    private static bool TryGetValue(object source, int key, out int value) => source is ImToolsDictionary map
        ? ImTools.ImHashMap.TryFind<int>(map, key, out value)
        : ((IReadOnlyDictionary<int, int>)source).TryGetValue(key, out value);

    private static void CheckContents(object source, Dictionary<int, int> expected, string context)
    {
        int count = source is ImToolsDictionary map ? map.Count() : ((IReadOnlyDictionary<int, int>)source).Count;
        Check(count == expected.Count, context + "/count");
        foreach (var pair in expected)
            Check(TryGetValue(source, pair.Key, out int value) && value == pair.Value, context + "/lookup contents");
        var enumerated = new Dictionary<int, int>();
        if (source is ImToolsDictionary imTools)
        {
            foreach (var pair in ImTools.ImHashMap.Enumerate<int>(imTools)) enumerated.Add(pair.Key, pair.Value);
        }
        else
        {
            foreach (var pair in (IReadOnlyDictionary<int, int>)source) enumerated.Add(pair.Key, pair.Value);
        }
        Check(Inputs.DictionaryEqual(enumerated, expected), context + "/enumerated contents");
    }

    private static void CheckRetainedRoots(string implementation, KeyValuePair<int, int>[] input, bool keepAll)
    {
        const int updates = 3;
        var roots = CreateRoots(implementation, input, keepAll, updates);
        Check(roots.Length == (keepAll ? updates + 1 : 1), implementation + "/retention root count");
        var expected = new Dictionary<int, int>(input);
        if (keepAll) CheckContents(roots[0], expected, implementation + "/retained original");
        for (int i = 0; i < updates; i++)
        {
            expected[input[i % input.Length].Key] = -i - 1;
            if (keepAll) CheckContents(roots[i + 1], expected, implementation + "/retained snapshot");
        }
        CheckContents(roots[^1], expected, implementation + "/retained final");
    }

    private static void CheckBuilderSnapshots(CompetitiveDictionaryWorkload w, Dictionary<int, int> expected, Dictionary<int, int> single)
    {
        var bcl = w.BclImmutable.ToBuilder();
        var bclBefore = bcl.ToImmutable();
        bcl[w.Edits[0].Key] = w.Edits[0].Value;
        CheckContents(bcl.ToImmutable(), single, "BclImmutable/reused builder");
        CheckContents(bclBefore, expected, "BclImmutable/builder snapshot preserved");
        CheckContents(w.BclImmutable, expected, "BclImmutable/builder source preserved");

        var persistent = w.ValuePersistent.ToBuilder();
        var persistentBefore = persistent.Build();
        persistent[w.Edits[0].Key] = w.Edits[0].Value;
        CheckContents(persistent.Build(), single, "ValuePersistent/reused builder");
        CheckContents(persistentBefore, expected, "ValuePersistent/builder snapshot preserved");
        CheckContents(w.ValuePersistent, expected, "ValuePersistent/builder source preserved");

        var hash = w.ValueHash.ToBuilder();
        var hashBefore = hash.Build();
        hash[w.Edits[0].Key] = w.Edits[0].Value;
        CheckContents(hash.Build(), single, "ValueHash/reused builder");
        CheckContents(hashBefore, expected, "ValueHash/builder snapshot preserved");
        CheckContents(w.ValueHash, expected, "ValueHash/builder source preserved");

        var trees = w.Trees.ToBuilder();
        var treesBefore = trees.ToImmutable();
        trees[w.Edits[0].Key] = w.Edits[0].Value;
        CheckContents(trees.ToImmutable(), single, "Trees/reused builder");
        CheckContents(treesBefore, expected, "Trees/builder snapshot preserved");
        CheckContents(w.Trees, expected, "Trees/builder source preserved");

        var badeend = w.Badeend.ToBuilder();
        badeend[w.Edits[0].Key] = w.Edits[0].Value;
        var intermediate = badeend.ToValueDictionary();
        badeend[w.Edits[1].Key] = w.Edits[1].Value;
        var final = badeend.Build();
        var twoEdits = new Dictionary<int, int>(single) { [w.Edits[1].Key] = w.Edits[1].Value };
        CheckContents(intermediate, single, "Badeend/reusable builder snapshot preserved");
        CheckContents(final, twoEdits, "Badeend/finalized builder");
        Check(badeend.IsReadOnly, "Badeend/builder is read-only after Build");
        bool rejectedMutation = false;
        try { badeend[w.Edits[2].Key] = w.Edits[2].Value; }
        catch (InvalidOperationException) { rejectedMutation = true; }
        Check(rejectedMutation, "Badeend/finalized builder rejects mutation");
        CheckContents(final, twoEdits, "Badeend/finalized snapshot preserved");
        CheckContents(w.Badeend, expected, "Badeend/builder source preserved");
    }

    private static void Check(bool condition, string context)
    {
        if (!condition) throw new InvalidOperationException("Benchmark workload mismatch: " + context);
    }
}
