using BenchmarkDotNet.Attributes;

namespace Immutive.ValueCollections.Benchmarks;

[MemoryDiagnoser]
public class OrderedSnapshotBenchmarks
{
    private ValueDictionaryBuilder<int, int> sorted = null!;
    private ValueOrderedDictionaryBuilder<int, int> ordered = null!;

    [GlobalSetup]
    public void Setup()
    {
        var input = Enumerable.Range(0, 4096).Select(i => new KeyValuePair<int, int>(2 * i, i)).ToArray();
        sorted = new(input, ValueDictionaryStorage.SortedArray);
        ordered = new(input);
        if (!SortedRebuild().Equals(SortedBuild()) || !OrderedRebuild().Equals(OrderedBuild()))
            throw new InvalidOperationException("Snapshot contents differ.");
    }

    [Benchmark] public IValueDictionary<int, int> SortedRebuild() => new ValueSortedArrayDictionary<int, int>(sorted);
    [Benchmark] public IValueDictionary<int, int> SortedBuild() => sorted.Build();
    [Benchmark] public ValueOrderedDictionary<int, int> OrderedRebuild() => new(ordered);
    [Benchmark] public ValueOrderedDictionary<int, int> OrderedBuild() => ordered.Build();
}

[MemoryDiagnoser]
public class OrderedEditSnapshotBenchmarks
{
    [Params(0, 2048, 4096)] public int Index { get; set; }
    private ValueDictionaryBuilder<int, int> sorted = null!;
    private ValueOrderedDictionaryBuilder<int, int> ordered = null!;

    [GlobalSetup]
    public void Setup()
    {
        var input = Enumerable.Range(0, 4096).Select(i => new KeyValuePair<int, int>(2 * i, i)).ToArray();
        sorted = new(input, ValueDictionaryStorage.SortedArray);
        ordered = new(input);
    }

    [Benchmark]
    public IValueDictionary<int, int> SortedInsertRemove()
    {
        int key = Index * 2 - 1;
        sorted.Add(key, 42);
        var snapshot = sorted.Build();
        sorted.Remove(key);
        return snapshot;
    }

    [Benchmark]
    public ValueOrderedDictionary<int, int> OrderedInsertRemove()
    {
        ordered.Insert(Index, Index * 2 - 1, 42);
        var snapshot = ordered.Build();
        ordered.RemoveAt(Index);
        return snapshot;
    }
}
