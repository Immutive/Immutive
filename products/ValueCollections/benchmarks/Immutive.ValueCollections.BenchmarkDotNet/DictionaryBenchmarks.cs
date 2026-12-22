using BenchmarkDotNet.Attributes;

namespace Immutive.ValueCollections.Benchmarks;

public abstract class DictionaryBenchmark
{
    [Params(32, 4096)] public int N { get; set; }
    [ParamsAllValues] public ValueDictionaryStorage Storage { get; set; }
    protected DictionaryWorkload Workload = null!;
    [GlobalSetup] public void Setup() => Workload = new(N, Storage);
}

[MemoryDiagnoser]
public class DictionaryConstructionBenchmarks : DictionaryBenchmark
{
    [Benchmark(Baseline = true)] public IReadOnlyDictionary<int, int> StandardDirect() => Workload.StandardConstruct();
    [Benchmark] public IValueDictionary<int, int> ValueDirect() => Workload.ValueConstruct();
    [Benchmark] public IValueDictionary<int, int> ValueFromInputBuilder() => Workload.ValueBuilderConstruct();
}

[MemoryDiagnoser]
public class DictionaryLookupBenchmarks : DictionaryBenchmark
{
    [Benchmark(Baseline = true, OperationsPerInvoke = Inputs.ProbeCount)]
    public int StandardMixedHitMiss() => Inputs.SumLookups(Workload.Standard, Workload.Probes);
    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount)]
    public int ValueMixedHitMiss() => Inputs.SumLookups(Workload.Value, Workload.Probes);
}

[MemoryDiagnoser]
public class DictionaryUpdateBenchmarks : DictionaryBenchmark
{
    [Benchmark(Baseline = true)] public IReadOnlyDictionary<int, int> StandardSnapshot() => Workload.StandardUpdate();
    [Benchmark] public IValueDictionary<int, int> ValueSnapshot() => Workload.ValueUpdate();
}

// Default CI ShortRun: five stores, three equivalent batches of sixteen edits.
[MemoryDiagnoser]
public class DictionaryBuilderBenchmarks
{
    [ParamsAllValues] public ValueDictionaryStorage Storage { get; set; }
    private DictionaryWorkload workload = null!;
    [GlobalSetup] public void Setup() => workload = new(4096, Storage);
    [Benchmark(Baseline = true)] public IReadOnlyDictionary<int, int> StandardSnapshotBatch() => workload.StandardBatch();
    [Benchmark] public IValueDictionary<int, int> ValueRepeatedSnapshots() => workload.ValueRepeated();
    [Benchmark] public IValueDictionary<int, int> ValueBuilderSnapshot() => workload.ValueBatch();
}

[MemoryDiagnoser]
public class DictionaryEnumerationBenchmarks
{
    [ParamsAllValues] public ValueDictionaryStorage Storage { get; set; }
    private DictionaryWorkload workload = null!;
    [GlobalSetup] public void Setup() => workload = new(4096, Storage);
    [Benchmark(Baseline = true)]
    public int Standard()
    {
        int sum = 0;
        foreach (var pair in workload.Standard) sum += pair.Value;
        return sum;
    }
    [Benchmark]
    public int Value()
    {
        int sum = 0;
        foreach (var pair in workload.Value) sum += pair.Value;
        return sum;
    }
}

[MemoryDiagnoser]
public class PipelineSmokeBenchmarks
{
    private DictionaryWorkload workload = null!;
    [GlobalSetup] public void Setup() => workload = new(32, ValueDictionaryStorage.PersistentHash);
    [Benchmark(Baseline = true)] public IReadOnlyDictionary<int, int> Standard() => workload.StandardConstruct();
    [Benchmark] public IValueDictionary<int, int> Value() => workload.ValueConstruct();
}
