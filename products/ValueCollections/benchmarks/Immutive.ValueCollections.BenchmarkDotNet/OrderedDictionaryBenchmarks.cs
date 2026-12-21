using BenchmarkDotNet.Attributes;

namespace Immutive.ValueCollections.Benchmarks;

public abstract class OrderedDictionaryBenchmark
{
    protected OrderedDictionaryWorkload Workload = null!;
    [GlobalSetup] public void Setup() => Workload = new();
}

[MemoryDiagnoser]
public class OrderedConstructionBenchmarks : OrderedDictionaryBenchmark
{
    [Benchmark(Baseline = true)] public OrderedDictionary<int, int> StandardDirect() => Workload.StandardConstruct();
    [Benchmark] public ValueOrderedDictionary<int, int> ValueDirect() => Workload.ValueConstruct();
    [Benchmark] public ValueOrderedDictionary<int, int> ValueFromInputBuilder() => Workload.ValueBuilderConstruct();
}

[MemoryDiagnoser]
public class OrderedLookupBenchmarks : OrderedDictionaryBenchmark
{
    [Benchmark(Baseline = true, OperationsPerInvoke = Inputs.ProbeCount)]
    public int StandardMixedHitMiss() => Inputs.SumLookups(Workload.Standard, Workload.Probes);
    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount)]
    public int ValueMixedHitMiss() => Inputs.SumLookups(Workload.Value, Workload.Probes);
}

[MemoryDiagnoser]
public class OrderedIndexBenchmarks : OrderedDictionaryBenchmark
{
    [Benchmark(Baseline = true, OperationsPerInvoke = Inputs.ProbeCount)]
    public int Standard() => Workload.StandardIndex();
    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount)]
    public int Value() => Workload.ValueIndex();
}

[MemoryDiagnoser]
public class OrderedReplaceBenchmarks : OrderedDictionaryBenchmark
{
    [Benchmark(Baseline = true)] public OrderedDictionary<int, int> StandardSnapshot() => Workload.StandardReplace();
    [Benchmark] public ValueOrderedDictionary<int, int> ValueSnapshot() => Workload.ValueReplace();
}

[MemoryDiagnoser]
public class OrderedInsertBenchmarks : OrderedDictionaryBenchmark
{
    [Benchmark(Baseline = true)] public OrderedDictionary<int, int> StandardSnapshot() => Workload.StandardInsert();
    [Benchmark] public ValueOrderedDictionary<int, int> ValueSnapshot() => Workload.ValueInsert();
}

[MemoryDiagnoser]
public class OrderedRemoveBenchmarks : OrderedDictionaryBenchmark
{
    [Benchmark(Baseline = true)] public OrderedDictionary<int, int> StandardSnapshot() => Workload.StandardRemove();
    [Benchmark] public ValueOrderedDictionary<int, int> ValueSnapshot() => Workload.ValueRemove();
}

[MemoryDiagnoser]
public class OrderedBuilderBenchmarks : OrderedDictionaryBenchmark
{
    [Benchmark(Baseline = true)] public OrderedDictionary<int, int> StandardSnapshotBatch() => Workload.StandardBatch();
    [Benchmark] public ValueOrderedDictionary<int, int> ValueRepeatedSnapshots() => Workload.ValueRepeated();
    [Benchmark] public ValueOrderedDictionary<int, int> ValueBuilderSnapshot() => Workload.ValueBatch();
}

[MemoryDiagnoser]
public class OrderedEnumerationBenchmarks : OrderedDictionaryBenchmark
{
    [Benchmark(Baseline = true)] public int Standard() => Workload.StandardEnumerate();
    [Benchmark] public int Value() => Workload.ValueEnumerate();
}

[MemoryDiagnoser]
public class OrderedEqualityBenchmarks : EqualityBenchmark
{
    protected override ContentKind WorkloadKind => ContentKind.OrderedDictionary;
}

[MemoryDiagnoser]
public class OrderedFirstUseBenchmarks : FirstUseBenchmark
{
    protected override ContentKind WorkloadKind => ContentKind.OrderedDictionary;
}

[MemoryDiagnoser]
public class OrderedNativeEqualityBenchmarks
{
    private ValueOrderedDictionary<int, int> left = null!, right = null!;

    [GlobalSetup]
    public void Setup()
    {
        var input = Inputs.Pairs(4096);
        left = new(input);
        right = new(input);
        if (!Native() || !Shared()) throw new InvalidOperationException("Ordered equality inputs differ.");
    }

    [Benchmark(Baseline = true)]
    public bool Shared() => ValueEquality.OrderedDictionaryEquals(left, right);

    [Benchmark]
    public bool Native() => left.Equals(right);
}

[MemoryDiagnoser]
public class OrderedSortedSetEqualityBenchmarks
{
    private ValueSortedSet<int> left = null!, right = null!;
    [GlobalSetup]
    public void Setup()
    {
        var input = Enumerable.Range(0, 4096).ToArray();
        left = new(input);
        right = new(input);
        if (!Native() || !Shared()) throw new InvalidOperationException("Sorted equality inputs differ.");
    }
    [Benchmark(Baseline = true)] public bool Shared() => ValueEquality.SetEquals(left, right);
    [Benchmark] public bool Native() => left.Equals(right);
}

[MemoryDiagnoser]
public class OrderedSortedTreeEqualityBenchmarks
{
    private ValueSortedDictionary<int, int> left = null!, right = null!;
    [GlobalSetup]
    public void Setup()
    {
        var input = Inputs.Pairs(4096);
        left = new(input);
        right = new(input);
        if (!Native() || !Shared()) throw new InvalidOperationException("Sorted equality inputs differ.");
    }
    [Benchmark(Baseline = true)] public bool Shared() => ValueEquality.DictionaryEquals(left, right);
    [Benchmark] public bool Native() => left.Equals(right);
}

[MemoryDiagnoser]
public class OrderedSortedArrayEqualityBenchmarks
{
    private ValueSortedArrayDictionary<int, int> left = null!, right = null!;
    [GlobalSetup]
    public void Setup()
    {
        var input = Inputs.Pairs(4096);
        left = new(input);
        right = new(input);
        if (!Native() || !Shared()) throw new InvalidOperationException("Sorted equality inputs differ.");
    }
    [Benchmark(Baseline = true)] public bool Shared() => ValueEquality.DictionaryEquals(left, right);
    [Benchmark] public bool Native() => left.Equals(right);
}
