using BenchmarkDotNet.Attributes;

namespace Immutive.ValueCollections.Benchmarks;

public abstract class SetBenchmark
{
    [Params(32, 4096)] public int N { get; set; }
    [ParamsAllValues] public ValueSetStorage Storage { get; set; }
    protected SetWorkload Workload = null!;
    [GlobalSetup] public void Setup() => Workload = new(N, Storage);
}

[MemoryDiagnoser]
public class SetConstructionBenchmarks : SetBenchmark
{
    [Benchmark(Baseline = true)] public IReadOnlySet<int> StandardDirect() => Workload.StandardConstruct();
    [Benchmark] public IValueSet<int> ValueDirect() => Workload.ValueConstruct();
    [Benchmark] public IValueSet<int> ValueFromInputBuilder() => Workload.ValueBuilderConstruct();
}

[MemoryDiagnoser]
public class SetLookupBenchmarks : SetBenchmark
{
    [Benchmark(Baseline = true, OperationsPerInvoke = Inputs.ProbeCount)]
    public int StandardMixedHitMiss() => Inputs.CountHits(Workload.Standard, Workload.Probes);
    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount)]
    public int ValueMixedHitMiss() => Inputs.CountHits(Workload.Value, Workload.Probes);
}

[MemoryDiagnoser]
public class SetUpdateBenchmarks : SetBenchmark
{
    [Benchmark(Baseline = true)] public IReadOnlySet<int> StandardSnapshot() => Workload.StandardUpdate();
    [Benchmark] public IValueSet<int> ValueSnapshot() => Workload.ValueUpdate();
}

[MemoryDiagnoser]
public class SetBuilderBenchmarks
{
    [ParamsAllValues] public ValueSetStorage Storage { get; set; }
    private SetWorkload workload = null!;
    [GlobalSetup] public void Setup() => workload = new(4096, Storage);
    [Benchmark(Baseline = true)] public IReadOnlySet<int> StandardSnapshotBatch() => workload.StandardBatch();
    [Benchmark] public IValueSet<int> ValueRepeatedSnapshots() => workload.ValueRepeated();
    [Benchmark] public IValueSet<int> ValueBuilderSnapshot() => workload.ValueBatch();
}
