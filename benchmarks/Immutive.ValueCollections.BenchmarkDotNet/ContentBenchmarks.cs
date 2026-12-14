using BenchmarkDotNet.Attributes;

namespace Immutive.ValueCollections.Benchmarks;

public abstract class EqualityBenchmark
{
    protected abstract ContentKind WorkloadKind { get; }
    private ContentWorkload workload = null!;
    private object standardA = null!, standardB = null!, valueA = null!, valueB = null!;

    [GlobalSetup]
    public void Setup()
    {
        workload = new(WorkloadKind);
        standardA = workload.CreateStandard();
        standardB = workload.CreateStandard();
        valueA = workload.CreateValue();
        valueB = workload.CreateValue();
        // Both sides measure repeated comparison, including warm queue caches.
        if (!workload.StandardEquals(standardA, standardB) || !valueA.Equals(valueB))
            throw new InvalidOperationException("Equality workload is not equivalent.");
    }

    [Benchmark(Baseline = true)] public bool StandardContentEquals() => workload.StandardEquals(standardA, standardB);
    [Benchmark] public bool ValueEquals() => valueA.Equals(valueB);
}

[MemoryDiagnoser]
public class EqualityBenchmarks : EqualityBenchmark
{
    [Params(ContentKind.Array, ContentKind.PersistentList, ContentKind.PersistentSet, ContentKind.HashSet,
        ContentKind.PersistentDictionary, ContentKind.HashDictionary, ContentKind.Queue)]
    public ContentKind Kind { get; set; }
    protected override ContentKind WorkloadKind => Kind;
}

// No baseline ratio joins these four distinct cache-state experiments. The
// first-use targets receive fresh, independent snapshots before EVERY iteration;
// construction is outside the timed region. Results are normalized per snapshot.
public abstract class FirstUseBenchmark
{
    public const int BatchSize = 256;
    protected abstract ContentKind WorkloadKind { get; }
    private ContentWorkload workload = null!;
    private object[] cachedA = null!, cachedB = null!, freshA = null!, freshB = null!;

    [GlobalSetup]
    public void Setup()
    {
        workload = new(WorkloadKind);
        cachedA = CreateBatch();
        cachedB = CreateBatch();
        for (int i = 0; i < BatchSize; i++)
        {
            if (!cachedA[i].Equals(cachedB[i])) throw new InvalidOperationException("Independent contents differ.");
            _ = cachedA[i].GetHashCode();
        }
    }

    private object[] CreateBatch()
    {
        var batch = new object[BatchSize];
        for (int i = 0; i < batch.Length; i++) batch[i] = workload.CreateValue();
        return batch;
    }

    [IterationSetup(Target = nameof(FirstEquals))]
    public void PrepareFirstEquals()
    {
        freshA = CreateBatch();
        freshB = CreateBatch();
    }

    [IterationSetup(Target = nameof(FirstHash))]
    public void PrepareFirstHash() => freshA = CreateBatch();

    [Benchmark(OperationsPerInvoke = BatchSize)]
    public int FirstEquals()
    {
        int equal = 0;
        for (int i = 0; i < BatchSize; i++) if (freshA[i].Equals(freshB[i])) equal++;
        return equal;
    }

    [Benchmark(OperationsPerInvoke = BatchSize)]
    public int RepeatedEquals()
    {
        int equal = 0;
        for (int i = 0; i < BatchSize; i++) if (cachedA[i].Equals(cachedB[i])) equal++;
        return equal;
    }

    [Benchmark(OperationsPerInvoke = BatchSize)]
    public int FirstHash()
    {
        int hash = 0;
        for (int i = 0; i < BatchSize; i++) hash = unchecked(hash + freshA[i].GetHashCode());
        return hash;
    }

    [Benchmark(OperationsPerInvoke = BatchSize)]
    public int CachedHash()
    {
        int hash = 0;
        for (int i = 0; i < BatchSize; i++) hash = unchecked(hash + cachedA[i].GetHashCode());
        return hash;
    }
}

[MemoryDiagnoser]
public class FirstUseBenchmarks : FirstUseBenchmark
{
    [Params(ContentKind.Array, ContentKind.PersistentDictionary, ContentKind.HashDictionary, ContentKind.Queue)]
    public ContentKind Kind { get; set; }
    protected override ContentKind WorkloadKind => Kind;
}
