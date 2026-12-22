using System.Collections.Immutable;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Immutive.ValueCollections.Benchmarks;

[MemoryDiagnoser, GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public class StackQueueBenchmarks
{
    private SpecializedWorkload workload = null!;
    [GlobalSetup]
    public void Setup()
    {
        workload = new();
        // Dequeue is intentionally steady-state; first queue traversal is in
        // FirstUseBenchmarks. Do not present this as the worst-case reversal.
        _ = workload.StandardQueue.Dequeue();
        _ = workload.Queue.Dequeue();
    }

    [Benchmark(Baseline = true), BenchmarkCategory("StackPush")]
    public ImmutableStack<int> StandardPush() => workload.StandardStack.Push(-1);
    [Benchmark, BenchmarkCategory("StackPush")]
    public ValueStack<int> ValuePush() => workload.Stack.Push(-1);
    [Benchmark(Baseline = true), BenchmarkCategory("StackPop")]
    public ImmutableStack<int> StandardPop() => workload.StandardStack.Pop();
    [Benchmark, BenchmarkCategory("StackPop")]
    public ValueStack<int> ValuePop() => workload.Stack.Pop();
    [Benchmark(Baseline = true), BenchmarkCategory("QueueEnqueue")]
    public ImmutableQueue<int> StandardEnqueue() => workload.StandardQueue.Enqueue(-1);
    [Benchmark, BenchmarkCategory("QueueEnqueue")]
    public ValueQueue<int> ValueEnqueue() => workload.Queue.Enqueue(-1);
    [Benchmark(Baseline = true), BenchmarkCategory("QueueWarmDequeue")]
    public ImmutableQueue<int> StandardDequeue() => workload.StandardQueue.Dequeue();
    [Benchmark, BenchmarkCategory("QueueWarmDequeue")]
    public ValueQueue<int> ValueDequeue() => workload.Queue.Dequeue();
}

[MemoryDiagnoser, GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public class SpecializedBuilderBenchmarks
{
    private SpecializedWorkload workload = null!;
    [GlobalSetup] public void Setup() => workload = new();
    [Benchmark(Baseline = true), BenchmarkCategory("DequeEdit16")]
    public ValueDeque<int> DequeRepeated() => workload.DequeRepeated();
    [Benchmark, BenchmarkCategory("DequeEdit16")]
    public ValueDeque<int> DequeBuilder() => workload.DequeBatch();
    [Benchmark(Baseline = true), BenchmarkCategory("MultiMapEdit16")]
    public ValueMultiMap<int, int> MultiMapRepeated() => workload.MultiMapRepeated();
    [Benchmark, BenchmarkCategory("MultiMapEdit16")]
    public ValueMultiMap<int, int> MultiMapBuilder() => workload.MultiMapBatch();
    [Benchmark(Baseline = true), BenchmarkCategory("PriorityEdit16")]
    public ValuePriorityQueue<int, int> PriorityRepeated() => workload.PriorityRepeated();
    [Benchmark, BenchmarkCategory("PriorityEdit16")]
    public ValuePriorityQueue<int, int> PriorityBuilder() => workload.PriorityBatch();
}

[MemoryDiagnoser, GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public class SpecializedConstructionBenchmarks
{
    private SpecializedWorkload workload = null!;
    [GlobalSetup] public void Setup() => workload = new();
    [Benchmark(Baseline = true), BenchmarkCategory("MultiMapConstruct")]
    public ValueMultiMap<int, int> MultiMapDirect() => workload.MultiMapConstruct();
    [Benchmark, BenchmarkCategory("MultiMapConstruct")]
    public ValueMultiMap<int, int> MultiMapBuilder() => workload.MultiMapBuilderConstruct();
    [Benchmark(Baseline = true), BenchmarkCategory("PriorityConstruct")]
    public ValuePriorityQueue<int, int> PriorityDirect() => workload.PriorityConstruct();
    [Benchmark, BenchmarkCategory("PriorityConstruct")]
    public ValuePriorityQueue<int, int> PriorityBuilder() => workload.PriorityBuilderConstruct();
}
