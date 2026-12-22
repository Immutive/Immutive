using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;

namespace Immutive.ValueCollections.Benchmarks;

/// <summary>Includes allocating/populating the external BCL collection and producing the value collection.</summary>
[MemoryDiagnoser, GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public class OwnershipConstructionBenchmarks
{
    public const int Count = 4096;
    internal int[] Input = null!;
    internal KeyValuePair<int, int>[] Pairs = null!;

    [GlobalSetup]
    public void Setup()
    {
        Input = Inputs.Items(Count);
        Pairs = Inputs.Pairs(Count);
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Array")]
    public ValueArray<int> ArrayCopy()
    {
        var source = (int[])Input.Clone();
        return new(source);
    }

    [Benchmark, BenchmarkCategory("Array")]
    public ValueArray<int> ArrayMove()
    {
        var source = (int[])Input.Clone();
        return ValueArray<int>.UnsafeMoveFrom(ref source);
    }

    [Benchmark(Baseline = true), BenchmarkCategory("HashSet")]
    public ValueHashSet<int> HashSetCopy()
    {
        var source = new HashSet<int>(Input);
        return new(source);
    }

    [Benchmark, BenchmarkCategory("HashSet")]
    public ValueHashSet<int> HashSetMove()
    {
        var source = new HashSet<int>(Input);
        return ValueHashSet<int>.UnsafeMoveFrom(ref source);
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Dictionary")]
    public ValueHashDictionary<int, int> DictionaryCopy()
    {
        var source = new Dictionary<int, int>(Pairs);
        return new(source);
    }

    [Benchmark, BenchmarkCategory("Dictionary")]
    public ValueHashDictionary<int, int> DictionaryMove()
    {
        var source = new Dictionary<int, int>(Pairs);
        return ValueHashDictionary<int, int>.UnsafeMoveFrom(ref source);
    }
}

/// <summary>Includes copying a snapshot into its builder, sixteen edits, and the final Build or MoveToImmutable.</summary>
[MemoryDiagnoser, GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public class OwnershipBuilderBenchmarks
{
    internal ValueArray<int> Array = null!;
    internal ValueHashSet<int> Set = null!;
    internal ValueHashDictionary<int, int> Dictionary = null!;
    internal int[] SetEdits = null!;
    internal KeyValuePair<int, int>[] DictionaryEdits = null!;

    [GlobalSetup]
    public void Setup()
    {
        Array = new(Enumerable.Range(0, OwnershipConstructionBenchmarks.Count));
        Set = new(Inputs.Items(OwnershipConstructionBenchmarks.Count));
        var pairs = Inputs.Pairs(OwnershipConstructionBenchmarks.Count);
        Dictionary = new(pairs);
        SetEdits = Enumerable.Range(OwnershipConstructionBenchmarks.Count, Inputs.EditCount).Select(Inputs.Key).ToArray();
        DictionaryEdits = pairs.Take(Inputs.EditCount)
            .Select(pair => new KeyValuePair<int, int>(pair.Key, -pair.Value)).ToArray();
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Array")]
    public IValueList<int> ArrayBuild()
    {
        var builder = Array.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder[i] = -i - 1;
        return builder.Build();
    }

    [Benchmark, BenchmarkCategory("Array")]
    public IValueList<int> ArrayMove()
    {
        var builder = Array.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder[i] = -i - 1;
        return builder.MoveToImmutable();
    }

    [Benchmark(Baseline = true), BenchmarkCategory("HashSet")]
    public IValueSet<int> HashSetBuild()
    {
        var builder = Set.ToBuilder();
        foreach (int item in SetEdits) builder.Add(item);
        return builder.Build();
    }

    [Benchmark, BenchmarkCategory("HashSet")]
    public IValueSet<int> HashSetMove()
    {
        var builder = Set.ToBuilder();
        foreach (int item in SetEdits) builder.Add(item);
        return builder.MoveToImmutable();
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Dictionary")]
    public IValueDictionary<int, int> DictionaryBuild()
    {
        var builder = Dictionary.ToBuilder();
        foreach (var pair in DictionaryEdits) builder[pair.Key] = pair.Value;
        return builder.Build();
    }

    [Benchmark, BenchmarkCategory("Dictionary")]
    public IValueDictionary<int, int> DictionaryMove()
    {
        var builder = Dictionary.ToBuilder();
        foreach (var pair in DictionaryEdits) builder[pair.Key] = pair.Value;
        return builder.MoveToImmutable();
    }
}

internal static class OwnershipChecks
{
    internal static void Run()
    {
        var construction = new OwnershipConstructionBenchmarks();
        construction.Setup();
        Check(construction.ArrayCopy().SequenceEqual(construction.Input), "array/copy");
        Check(construction.ArrayMove().SequenceEqual(construction.Input), "array/move");
        var setExpected = new HashSet<int>(construction.Input);
        CheckSet(construction.HashSetCopy(), setExpected, "set/copy");
        CheckSet(construction.HashSetMove(), setExpected, "set/move");
        var dictionaryExpected = new Dictionary<int, int>(construction.Pairs);
        Check(Inputs.DictionaryEqual(construction.DictionaryCopy(), dictionaryExpected), "dictionary/copy");
        Check(Inputs.DictionaryEqual(construction.DictionaryMove(), dictionaryExpected), "dictionary/move");

        var batches = new OwnershipBuilderBenchmarks();
        batches.Setup();
        int[] expectedArray = Enumerable.Range(0, OwnershipConstructionBenchmarks.Count).ToArray();
        for (int i = 0; i < Inputs.EditCount; i++) expectedArray[i] = -i - 1;
        Check(batches.ArrayBuild().SequenceEqual(expectedArray), "array/builder build");
        Check(batches.ArrayMove().SequenceEqual(expectedArray), "array/builder move");
        var expectedSet = new HashSet<int>(batches.Set);
        expectedSet.UnionWith(batches.SetEdits);
        Check(expectedSet.Count == OwnershipConstructionBenchmarks.Count + Inputs.EditCount, "set/absent edits");
        CheckSet(batches.HashSetBuild(), expectedSet, "set/builder build");
        CheckSet(batches.HashSetMove(), expectedSet, "set/builder move");
        var expectedDictionary = new Dictionary<int, int>(batches.Dictionary);
        foreach (var pair in batches.DictionaryEdits) expectedDictionary[pair.Key] = pair.Value;
        Check(Inputs.DictionaryEqual(batches.DictionaryBuild(), expectedDictionary), "dictionary/builder build");
        Check(Inputs.DictionaryEqual(batches.DictionaryMove(), expectedDictionary), "dictionary/builder move");
        CheckSet(batches.Set, setExpected, "set/source preserved");
        Check(Inputs.DictionaryEqual(batches.Dictionary, dictionaryExpected), "dictionary/source preserved");

        var arrayBuilder = batches.Array.ToBuilder();
        arrayBuilder[0] = -1;
        var movedArray = arrayBuilder.MoveToImmutable();
        Check(arrayBuilder.Count == 0, "array/moved builder empty");
        arrayBuilder.Add(123456);
        Check(movedArray.Count == OwnershipConstructionBenchmarks.Count && movedArray[0] == -1,
            "array/moved snapshot preserved");
        Check(batches.Array.SequenceEqual(Enumerable.Range(0, OwnershipConstructionBenchmarks.Count)), "array/source preserved");

        var setBuilder = batches.Set.ToBuilder();
        setBuilder.Add(batches.SetEdits[0]);
        var movedSet = setBuilder.MoveToImmutable();
        Check(setBuilder.Count == 0, "set/moved builder empty");
        setBuilder.Add(batches.SetEdits[1]);
        Check(movedSet.Count == OwnershipConstructionBenchmarks.Count + 1 &&
            movedSet.Contains(batches.SetEdits[0]) && !movedSet.Contains(batches.SetEdits[1]), "set/moved snapshot preserved");

        var dictionaryBuilder = batches.Dictionary.ToBuilder();
        dictionaryBuilder[batches.DictionaryEdits[0].Key] = batches.DictionaryEdits[0].Value;
        var movedDictionary = dictionaryBuilder.MoveToImmutable();
        Check(dictionaryBuilder.Count == 0, "dictionary/moved builder empty");
        dictionaryBuilder[batches.DictionaryEdits[0].Key] = 123456;
        Check(movedDictionary[batches.DictionaryEdits[0].Key] == batches.DictionaryEdits[0].Value,
            "dictionary/moved snapshot preserved");
        Console.WriteLine("Ownership workload contracts passed: construction includes fresh BCL source; builder batches include sixteen changed edits; moved snapshots survive reuse.");
    }

    private static void CheckSet(IEnumerable<int> actual, HashSet<int> expected, string name)
    {
        int[] items = actual.ToArray();
        Check(items.Length == expected.Count && expected.SetEquals(items), name);
    }

    private static void Check(bool condition, string context)
    {
        if (!condition) throw new InvalidOperationException("Ownership workload mismatch: " + context);
    }
}
