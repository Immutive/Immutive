using System.Collections.Immutable;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Immutive.ValueCollections.Benchmarks;

public abstract class SequenceBenchmark
{
    [Params(32, 4096)] public int N { get; set; }
    protected SequenceWorkload Workload = null!;
    [GlobalSetup] public void Setup() => Workload = new(N);
}

[MemoryDiagnoser, GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public class ArrayBenchmarks : SequenceBenchmark
{
    [Benchmark(Baseline = true), BenchmarkCategory("Construct")]
    public ImmutableArray<int> StandardDirect() => Workload.ArrayConstruct();
    [Benchmark, BenchmarkCategory("Construct")]
    public ValueArray<int> ValueDirect() => Workload.ValueArrayConstruct();
    [Benchmark, BenchmarkCategory("Construct")]
    public IValueList<int> ValueFromInputBuilder() => Workload.ValueArrayBuilderConstruct();
    [Benchmark(Baseline = true, OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Index")]
    public int StandardIndex() => Workload.ArrayIndex();
    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Index")]
    public int ValueIndex() => Workload.ValueArrayIndex();
    [Benchmark(Baseline = true), BenchmarkCategory("Update")]
    public ImmutableArray<int> StandardSnapshot() => Workload.StandardArray.SetItem(N / 2, -1);
    [Benchmark, BenchmarkCategory("Update")]
    public ValueArray<int> ValueSnapshot() => Workload.ValueArray.SetItem(N / 2, -1);
}

[MemoryDiagnoser, GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public class ListBenchmarks : SequenceBenchmark
{
    [Benchmark(Baseline = true), BenchmarkCategory("Construct")]
    public ImmutableList<int> StandardDirect() => Workload.ListConstruct();
    [Benchmark, BenchmarkCategory("Construct")]
    public ValueList<int> ValueDirect() => Workload.ValueListConstruct();
    [Benchmark, BenchmarkCategory("Construct")]
    public IValueList<int> ValueFromInputBuilder() => Workload.ValueListBuilderConstruct();
    [Benchmark(Baseline = true, OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Index")]
    public int StandardIndex() => Workload.ListIndex();
    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Index")]
    public int ValueIndex() => Workload.ValueListIndex();
    [Benchmark(Baseline = true), BenchmarkCategory("Update")]
    public ImmutableList<int> StandardSnapshot() => Workload.StandardList.SetItem(N / 2, -1);
    [Benchmark, BenchmarkCategory("Update")]
    public ValueList<int> ValueSnapshot() => Workload.ValueList.SetItem(N / 2, -1);
}

[MemoryDiagnoser]
public class ArrayBuilderBenchmarks
{
    private SequenceWorkload workload = null!;
    [GlobalSetup] public void Setup() => workload = new(4096);
    [Benchmark(Baseline = true)] public ImmutableArray<int> StandardSnapshotBatch() => workload.ArrayBatch();
    [Benchmark] public IValueList<int> ValueRepeatedSnapshots() => workload.ValueRepeated(ValueListStorage.Array);
    [Benchmark] public IValueList<int> ValueBuilderSnapshot() => workload.ValueBatch(ValueListStorage.Array);
}

[MemoryDiagnoser]
public class ListBuilderBenchmarks
{
    private SequenceWorkload workload = null!;
    [GlobalSetup] public void Setup() => workload = new(4096);
    [Benchmark(Baseline = true)] public ImmutableList<int> StandardSnapshotBatch() => workload.ListBatch();
    [Benchmark] public IValueList<int> ValueRepeatedSnapshots() => workload.ValueRepeated(ValueListStorage.Persistent);
    [Benchmark] public IValueList<int> ValueBuilderSnapshot() => workload.ValueBatch(ValueListStorage.Persistent);
}
