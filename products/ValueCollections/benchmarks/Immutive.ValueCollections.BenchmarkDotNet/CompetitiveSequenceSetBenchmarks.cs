using System.Collections.Frozen;
using System.Collections.Immutable;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using BadeendCollections = Badeend.ValueCollections;
using TreeCollections = TunnelVisionLabs.Collections.Trees.Immutable;
using TreeList = TunnelVisionLabs.Collections.Trees.Immutable.ImmutableTreeList<int>;
using TreeSet = TunnelVisionLabs.Collections.Trees.Immutable.ImmutableTreeSet<int>;

namespace Immutive.ValueCollections.Benchmarks;

[MemoryDiagnoser, GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public class CompetitiveSequenceBenchmarks
{
    public const int Count = 4096;
    internal int[] Input = null!;
    private int[] indices = null!;
    internal ImmutableArray<int> BclArray;
    internal ImmutableList<int> BclList = null!;
    internal ValueArray<int> Array = null!;
    internal ValueList<int> List = null!;
    internal BadeendCollections.ValueList<int> Badeend = null!;
    internal TreeList Tree = null!;
    internal ImmutableArray<int> EqualBclArray;
    internal ImmutableList<int> EqualBclList = null!;
    internal ValueArray<int> EqualArray = null!;
    internal ValueList<int> EqualList = null!;
    internal BadeendCollections.ValueList<int> EqualBadeend = null!;
    internal TreeList EqualTree = null!;

    [GlobalSetup]
    public void Setup()
    {
        Input = Enumerable.Range(0, Count).ToArray();
        indices = Enumerable.Range(0, Inputs.ProbeCount).Select(i => (i * 97) % Count).ToArray();
        BclArray = BclArrayConstruct();
        BclList = BclListConstruct();
        Array = ValueArrayConstruct();
        List = ValueListConstruct();
        Badeend = BadeendConstruct();
        Tree = TreeConstruct();
        EqualBclArray = BclArrayConstruct();
        EqualBclList = BclListConstruct();
        EqualArray = ValueArrayConstruct();
        EqualList = ValueListConstruct();
        EqualBadeend = BadeendConstruct();
        EqualTree = TreeConstruct();
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Construct")]
    public ImmutableArray<int> BclArrayConstruct() => ImmutableArray.CreateRange(Input);
    [Benchmark, BenchmarkCategory("Construct")]
    public ImmutableList<int> BclListConstruct() => ImmutableList.CreateRange(Input);
    [Benchmark, BenchmarkCategory("Construct")]
    public ValueArray<int> ValueArrayConstruct() => new(Input);
    [Benchmark, BenchmarkCategory("Construct")]
    public ValueList<int> ValueListConstruct() => new(Input);
    [Benchmark, BenchmarkCategory("Construct")]
    public BadeendCollections.ValueList<int> BadeendConstruct() => BadeendCollections.ValueList.Create<int>(Input.AsSpan());
    [Benchmark, BenchmarkCategory("Construct")]
    public TreeList TreeConstruct() => TreeCollections.ImmutableTreeList.CreateRange<int>(Input);

    [Benchmark(Baseline = true, OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Index")]
    public int BclArrayIndex()
    {
        int sum = 0;
        foreach (int index in indices) sum += BclArray[index];
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Index")]
    public int BclListIndex()
    {
        int sum = 0;
        foreach (int index in indices) sum += BclList[index];
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Index")]
    public int ValueArrayIndex()
    {
        int sum = 0;
        foreach (int index in indices) sum += Array[index];
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Index")]
    public int ValueListIndex()
    {
        int sum = 0;
        foreach (int index in indices) sum += List[index];
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Index")]
    public int BadeendIndex()
    {
        int sum = 0;
        foreach (int index in indices) sum += Badeend[index];
        return sum;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Index")]
    public int TreeIndex()
    {
        int sum = 0;
        foreach (int index in indices) sum += Tree[index];
        return sum;
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Snapshot")]
    public ImmutableArray<int> BclArraySnapshot() => BclArray.SetItem(Count / 2, -1);
    [Benchmark, BenchmarkCategory("Snapshot")]
    public ImmutableList<int> BclListSnapshot() => BclList.SetItem(Count / 2, -1);
    [Benchmark, BenchmarkCategory("Snapshot")]
    public ValueArray<int> ValueArraySnapshot() => Array.SetItem(Count / 2, -1);
    [Benchmark, BenchmarkCategory("Snapshot")]
    public ValueList<int> ValueListSnapshot() => List.SetItem(Count / 2, -1);
    [Benchmark, BenchmarkCategory("Snapshot")]
    public BadeendCollections.ValueList<int> BadeendSnapshot()
    {
        var builder = Badeend.ToBuilder();
        builder[Count / 2] = -1;
        return builder.Build();
    }

    [Benchmark, BenchmarkCategory("Snapshot")]
    public TreeList TreeSnapshot() => Tree.SetItem(Count / 2, -1);

    [Benchmark(Baseline = true), BenchmarkCategory("Batch")]
    public ImmutableArray<int> BclArrayBatch()
    {
        var builder = BclArray.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder[i] = -i - 1;
        // This exact-size private buffer is handed off once; the builder does not escape.
        return builder.MoveToImmutable();
    }

    [Benchmark, BenchmarkCategory("Batch")]
    public ImmutableList<int> BclListBatch()
    {
        var builder = BclList.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder[i] = -i - 1;
        return builder.ToImmutable();
    }

    [Benchmark, BenchmarkCategory("Batch")]
    public IValueList<int> ValueArrayBatch()
    {
        var builder = Array.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder[i] = -i - 1;
        return builder.Build();
    }

    [Benchmark, BenchmarkCategory("Batch")]
    public IValueList<int> ValueListBatch()
    {
        var builder = List.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder[i] = -i - 1;
        return builder.Build();
    }

    [Benchmark, BenchmarkCategory("Batch")]
    public BadeendCollections.ValueList<int> BadeendBatch()
    {
        var builder = Badeend.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder[i] = -i - 1;
        return builder.Build();
    }

    [Benchmark, BenchmarkCategory("Batch")]
    public TreeList TreeBatch()
    {
        var builder = Tree.ToBuilder();
        for (int i = 0; i < Inputs.EditCount; i++) builder[i] = -i - 1;
        return builder.ToImmutable();
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Enumerate")]
    public int BclArrayEnumerate()
    {
        int sum = 0;
        foreach (int item in BclArray) sum = unchecked(sum + item);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int BclListEnumerate()
    {
        int sum = 0;
        foreach (int item in BclList) sum = unchecked(sum + item);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int ValueArrayEnumerate()
    {
        int sum = 0;
        foreach (int item in Array) sum = unchecked(sum + item);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int ValueListEnumerate()
    {
        int sum = 0;
        foreach (int item in List) sum = unchecked(sum + item);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int BadeendEnumerate()
    {
        int sum = 0;
        foreach (int item in Badeend) sum = unchecked(sum + item);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int TreeEnumerate()
    {
        int sum = 0;
        foreach (int item in Tree) sum = unchecked(sum + item);
        return sum;
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Equality")]
    public bool BclArrayEquality() => BclArray.AsSpan().SequenceEqual(EqualBclArray.AsSpan());
    [Benchmark, BenchmarkCategory("Equality")]
    public bool BclListEquality() => BclList.SequenceEqual(EqualBclList);
    [Benchmark, BenchmarkCategory("Equality")]
    public bool ValueArrayEquality() => Array.Equals(EqualArray);
    [Benchmark, BenchmarkCategory("Equality")]
    public bool ValueListEquality() => List.Equals(EqualList);
    [Benchmark, BenchmarkCategory("Equality")]
    public bool BadeendEquality() => Badeend.Equals(EqualBadeend);
    [Benchmark, BenchmarkCategory("Equality")]
    public bool TreeEquality() => Tree.SequenceEqual(EqualTree);
}

[MemoryDiagnoser, GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory), CategoriesColumn]
public class CompetitiveSetBenchmarks
{
    public const int Count = 4096;
    internal int[] Input = null!;
    internal int[] Edits = null!;
    private int[] probes = null!;
    internal ImmutableHashSet<int> BclSet = null!;
    internal FrozenSet<int> Frozen = null!;
    internal ValueSet<int> Persistent = null!;
    internal ValueHashSet<int> Hash = null!;
    internal BadeendCollections.ValueSet<int> Badeend = null!;
    internal TreeSet Tree = null!;
    internal ImmutableHashSet<int> EqualBclSet = null!;
    internal FrozenSet<int> EqualFrozen = null!;
    private ValueFrozenSet<int> valueFrozen = null!, equalValueFrozen = null!;
    internal ValueSet<int> EqualPersistent = null!;
    internal ValueHashSet<int> EqualHash = null!;
    internal BadeendCollections.ValueSet<int> EqualBadeend = null!;
    internal TreeSet EqualTree = null!;

    [GlobalSetup]
    public void Setup()
    {
        Input = Inputs.Items(Count);
        Edits = Enumerable.Range(Count, Inputs.EditCount).Select(Inputs.Key).ToArray();
        probes = Inputs.Probes(Input);
        BclSet = BclSetConstruct();
        Frozen = FrozenConstruct();
        Persistent = ValueSetConstruct();
        Hash = ValueHashSetConstruct();
        Badeend = BadeendConstruct();
        Tree = TreeConstruct();
        EqualBclSet = BclSetConstruct();
        EqualFrozen = FrozenConstruct();
        valueFrozen = new(Input);
        equalValueFrozen = new(Input);
        if (!ValueFrozenNativeEquality() || !ValueFrozenSharedEquality())
            throw new InvalidOperationException("Frozen set equality inputs differ.");
        EqualPersistent = ValueSetConstruct();
        EqualHash = ValueHashSetConstruct();
        EqualBadeend = BadeendConstruct();
        EqualTree = TreeConstruct();
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Construct")]
    public ImmutableHashSet<int> BclSetConstruct() => ImmutableHashSet.CreateRange(Input);
    [Benchmark, BenchmarkCategory("Construct")]
    public FrozenSet<int> FrozenConstruct() => Input.ToFrozenSet();
    [Benchmark, BenchmarkCategory("Construct")]
    public ValueSet<int> ValueSetConstruct() => new(Input);
    [Benchmark, BenchmarkCategory("Construct")]
    public ValueHashSet<int> ValueHashSetConstruct() => new(Input);
    [Benchmark, BenchmarkCategory("Construct")]
    public BadeendCollections.ValueSet<int> BadeendConstruct() => BadeendCollections.ValueSet.Create<int>(Input.AsSpan());
    [Benchmark, BenchmarkCategory("Construct")]
    public TreeSet TreeConstruct() => TreeCollections.ImmutableTreeSet.CreateRange<int>(Input);

    [Benchmark(Baseline = true, OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int BclSetLookup()
    {
        int hits = 0;
        foreach (int probe in probes) if (BclSet.Contains(probe)) hits++;
        return hits;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int FrozenLookup()
    {
        int hits = 0;
        foreach (int probe in probes) if (Frozen.Contains(probe)) hits++;
        return hits;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int ValueSetLookup()
    {
        int hits = 0;
        foreach (int probe in probes) if (Persistent.Contains(probe)) hits++;
        return hits;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int ValueHashSetLookup()
    {
        int hits = 0;
        foreach (int probe in probes) if (Hash.Contains(probe)) hits++;
        return hits;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int BadeendLookup()
    {
        int hits = 0;
        foreach (int probe in probes) if (Badeend.Contains(probe)) hits++;
        return hits;
    }

    [Benchmark(OperationsPerInvoke = Inputs.ProbeCount), BenchmarkCategory("Lookup")]
    public int TreeLookup()
    {
        int hits = 0;
        foreach (int probe in probes) if (Tree.Contains(probe)) hits++;
        return hits;
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Snapshot")]
    public ImmutableHashSet<int> BclSetSnapshot() => BclSet.Add(Edits[0]);
    [Benchmark, BenchmarkCategory("Snapshot")]
    public FrozenSet<int> FrozenSnapshot()
    {
        var builder = new HashSet<int>(Frozen);
        builder.Add(Edits[0]);
        return builder.ToFrozenSet();
    }

    [Benchmark, BenchmarkCategory("Snapshot")]
    public ValueSet<int> ValueSetSnapshot() => Persistent.Add(Edits[0]);
    [Benchmark, BenchmarkCategory("Snapshot")]
    public ValueHashSet<int> ValueHashSetSnapshot() => Hash.Add(Edits[0]);
    [Benchmark, BenchmarkCategory("Snapshot")]
    public BadeendCollections.ValueSet<int> BadeendSnapshot()
    {
        var builder = Badeend.ToBuilder();
        builder.Add(Edits[0]);
        return builder.Build();
    }

    [Benchmark, BenchmarkCategory("Snapshot")]
    public TreeSet TreeSnapshot() => Tree.Add(Edits[0]);

    [Benchmark(Baseline = true), BenchmarkCategory("Batch")]
    public ImmutableHashSet<int> BclSetBatch()
    {
        var builder = BclSet.ToBuilder();
        foreach (int item in Edits) builder.Add(item);
        return builder.ToImmutable();
    }

    [Benchmark, BenchmarkCategory("Batch")]
    public FrozenSet<int> FrozenBatch()
    {
        var builder = new HashSet<int>(Frozen);
        foreach (int item in Edits) builder.Add(item);
        return builder.ToFrozenSet();
    }

    [Benchmark, BenchmarkCategory("Batch")]
    public IValueSet<int> ValueSetBatch()
    {
        var builder = Persistent.ToBuilder();
        foreach (int item in Edits) builder.Add(item);
        return builder.Build();
    }

    [Benchmark, BenchmarkCategory("Batch")]
    public IValueSet<int> ValueHashSetBatch()
    {
        var builder = Hash.ToBuilder();
        foreach (int item in Edits) builder.Add(item);
        return builder.Build();
    }

    [Benchmark, BenchmarkCategory("Batch")]
    public BadeendCollections.ValueSet<int> BadeendBatch()
    {
        var builder = Badeend.ToBuilder();
        foreach (int item in Edits) builder.Add(item);
        return builder.Build();
    }

    [Benchmark, BenchmarkCategory("Batch")]
    public TreeSet TreeBatch()
    {
        var builder = Tree.ToBuilder();
        foreach (int item in Edits) builder.Add(item);
        return builder.ToImmutable();
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Enumerate")]
    public int BclSetEnumerate()
    {
        int sum = 0;
        foreach (int item in BclSet) sum = unchecked(sum + item);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int FrozenEnumerate()
    {
        int sum = 0;
        foreach (int item in Frozen) sum = unchecked(sum + item);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int ValueSetEnumerate()
    {
        int sum = 0;
        foreach (int item in Persistent) sum = unchecked(sum + item);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int ValueHashSetEnumerate()
    {
        int sum = 0;
        foreach (int item in Hash) sum = unchecked(sum + item);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int BadeendEnumerate()
    {
        int sum = 0;
        foreach (int item in Badeend) sum = unchecked(sum + item);
        return sum;
    }

    [Benchmark, BenchmarkCategory("Enumerate")]
    public int TreeEnumerate()
    {
        int sum = 0;
        foreach (int item in Tree) sum = unchecked(sum + item);
        return sum;
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Equality")]
    public bool BclSetEquality() => BclSet.SetEquals(EqualBclSet);
    [Benchmark, BenchmarkCategory("Equality")]
    public bool FrozenEquality() => Frozen.SetEquals(EqualFrozen);
    [Benchmark, BenchmarkCategory("Equality")]
    public bool ValueFrozenNativeEquality() => valueFrozen.Equals(equalValueFrozen);
    [Benchmark, BenchmarkCategory("Equality")]
    public bool ValueFrozenSharedEquality() => ValueEquality.SetEquals(valueFrozen, equalValueFrozen);
    [Benchmark, BenchmarkCategory("Equality")]
    public bool ValueSetEquality() => Persistent.Equals(EqualPersistent);
    [Benchmark, BenchmarkCategory("Equality")]
    public bool ValueHashSetEquality() => Hash.Equals(EqualHash);
    [Benchmark, BenchmarkCategory("Equality")]
    public bool BadeendEquality() => Badeend.Equals(EqualBadeend);
    [Benchmark, BenchmarkCategory("Equality")]
    public bool TreeEquality() => Tree.SetEquals(EqualTree);
}

internal static class CompetitiveSequenceSetChecks
{
    internal static void Run()
    {
        CheckSequences();
        CheckSets();
        Console.WriteLine($"Competitive sequence/set semantic checks passed: 72 benchmark methods; N=4096; seed={Inputs.Seed}. No timing assertions.");
    }

    private static void CheckSequences()
    {
        var workload = new CompetitiveSequenceBenchmarks();
        workload.Setup();
        // Common enumeration types and delegates are confined to semantic checks.
        // Timed methods above retain native receivers and the ImmutableArray struct return type.
        var cases = new (string Name, Func<IEnumerable<int>> Construct, Func<int> Index,
            Func<IEnumerable<int>> Snapshot, Func<IEnumerable<int>> Batch, Func<int> Enumerate, Func<bool> Equality)[]
        {
            ("ImmutableArray", () => workload.BclArrayConstruct(), workload.BclArrayIndex,
                () => workload.BclArraySnapshot(), () => workload.BclArrayBatch(), workload.BclArrayEnumerate, workload.BclArrayEquality),
            ("ImmutableList", workload.BclListConstruct, workload.BclListIndex,
                workload.BclListSnapshot, workload.BclListBatch, workload.BclListEnumerate, workload.BclListEquality),
            ("ValueArray", workload.ValueArrayConstruct, workload.ValueArrayIndex,
                workload.ValueArraySnapshot, workload.ValueArrayBatch, workload.ValueArrayEnumerate, workload.ValueArrayEquality),
            ("ValueList", workload.ValueListConstruct, workload.ValueListIndex,
                workload.ValueListSnapshot, workload.ValueListBatch, workload.ValueListEnumerate, workload.ValueListEquality),
            ("Badeend.ValueList", workload.BadeendConstruct, workload.BadeendIndex,
                workload.BadeendSnapshot, workload.BadeendBatch, workload.BadeendEnumerate, workload.BadeendEquality),
            ("ImmutableTreeList", workload.TreeConstruct, workload.TreeIndex,
                workload.TreeSnapshot, workload.TreeBatch, workload.TreeEnumerate, workload.TreeEquality)
        };
        int[] single = (int[])workload.Input.Clone();
        single[CompetitiveSequenceBenchmarks.Count / 2] = -1;
        int[] batch = (int[])workload.Input.Clone();
        for (int i = 0; i < Inputs.EditCount; i++) batch[i] = -i - 1;
        int expectedIndex = Enumerable.Range(0, Inputs.ProbeCount).Sum(i => (i * 97) % CompetitiveSequenceBenchmarks.Count);
        int expectedSum = workload.Input.Sum();
        foreach (var entry in cases)
        {
            Check(entry.Construct().SequenceEqual(workload.Input), entry.Name + "/construct");
            Check(entry.Index() == expectedIndex, entry.Name + "/index");
            Check(entry.Snapshot().SequenceEqual(single), entry.Name + "/single changed snapshot");
            Check(entry.Batch().SequenceEqual(batch), entry.Name + "/16-edit snapshot");
            Check(entry.Enumerate() == expectedSum, entry.Name + "/enumerate");
            Check(entry.Equality(), entry.Name + "/independent equality");
        }
        Check(!workload.BclArray.Equals(workload.EqualBclArray), "ImmutableArray/independent backing arrays");
        Check(!ReferenceEquals(workload.BclList, workload.EqualBclList), "ImmutableList/independent snapshots");
        Check(!ReferenceEquals(workload.Array, workload.EqualArray), "ValueArray/independent snapshots");
        Check(!ReferenceEquals(workload.List, workload.EqualList), "ValueList/independent snapshots");
        Check(!ReferenceEquals(workload.Badeend, workload.EqualBadeend), "Badeend.ValueList/independent snapshots");
        Check(!ReferenceEquals(workload.Tree, workload.EqualTree), "ImmutableTreeList/independent snapshots");

        var arrayBuilder = workload.BclArray.ToBuilder();
        arrayBuilder[0] = -1;
        var arrayBefore = arrayBuilder.ToImmutable();
        arrayBuilder[0] = -2;
        CheckSequenceSnapshots(arrayBefore, arrayBuilder.ToImmutable(), workload.Input, "ImmutableArray");

        var listBuilder = workload.BclList.ToBuilder();
        listBuilder[0] = -1;
        var listBefore = listBuilder.ToImmutable();
        listBuilder[0] = -2;
        CheckSequenceSnapshots(listBefore, listBuilder.ToImmutable(), workload.Input, "ImmutableList");

        var valueArrayBuilder = workload.Array.ToBuilder();
        valueArrayBuilder[0] = -1;
        var valueArrayBefore = valueArrayBuilder.Build();
        valueArrayBuilder[0] = -2;
        CheckSequenceSnapshots(valueArrayBefore, valueArrayBuilder.Build(), workload.Input, "ValueArray");

        var valueListBuilder = workload.List.ToBuilder();
        valueListBuilder[0] = -1;
        var valueListBefore = valueListBuilder.Build();
        valueListBuilder[0] = -2;
        CheckSequenceSnapshots(valueListBefore, valueListBuilder.Build(), workload.Input, "ValueList");

        var badeendBuilder = workload.Badeend.ToBuilder();
        badeendBuilder[0] = -1;
        var badeendBefore = badeendBuilder.ToValueList();
        badeendBuilder[0] = -2;
        var badeendAfter = badeendBuilder.Build();
        CheckFrozenBuilder(() => badeendBuilder[0] = -3, "Badeend.ValueList");
        CheckSequenceSnapshots(badeendBefore, badeendAfter, workload.Input, "Badeend.ValueList");

        var treeBuilder = workload.Tree.ToBuilder();
        treeBuilder[0] = -1;
        var treeBefore = treeBuilder.ToImmutable();
        treeBuilder[0] = -2;
        CheckSequenceSnapshots(treeBefore, treeBuilder.ToImmutable(), workload.Input, "ImmutableTreeList");

        foreach (var source in new (string Name, IEnumerable<int> Items)[]
        {
            ("ImmutableArray", workload.BclArray), ("ImmutableList", workload.BclList),
            ("ValueArray", workload.Array), ("ValueList", workload.List),
            ("Badeend.ValueList", workload.Badeend), ("ImmutableTreeList", workload.Tree)
        })
            Check(source.Items.SequenceEqual(workload.Input), source.Name + "/source preserved");
    }

    private static void CheckSets()
    {
        var workload = new CompetitiveSetBenchmarks();
        workload.Setup();
        var cases = new (string Name, Func<IEnumerable<int>> Construct, Func<int> Lookup,
            Func<IEnumerable<int>> Snapshot, Func<IEnumerable<int>> Batch, Func<int> Enumerate, Func<bool> Equality)[]
        {
            ("ImmutableHashSet", workload.BclSetConstruct, workload.BclSetLookup,
                workload.BclSetSnapshot, workload.BclSetBatch, workload.BclSetEnumerate, workload.BclSetEquality),
            ("FrozenSet", workload.FrozenConstruct, workload.FrozenLookup,
                workload.FrozenSnapshot, workload.FrozenBatch, workload.FrozenEnumerate, workload.FrozenEquality),
            ("ValueSet", workload.ValueSetConstruct, workload.ValueSetLookup,
                workload.ValueSetSnapshot, workload.ValueSetBatch, workload.ValueSetEnumerate, workload.ValueSetEquality),
            ("ValueHashSet", workload.ValueHashSetConstruct, workload.ValueHashSetLookup,
                workload.ValueHashSetSnapshot, workload.ValueHashSetBatch, workload.ValueHashSetEnumerate, workload.ValueHashSetEquality),
            ("Badeend.ValueSet", workload.BadeendConstruct, workload.BadeendLookup,
                workload.BadeendSnapshot, workload.BadeendBatch, workload.BadeendEnumerate, workload.BadeendEquality),
            ("ImmutableTreeSet", workload.TreeConstruct, workload.TreeLookup,
                workload.TreeSnapshot, workload.TreeBatch, workload.TreeEnumerate, workload.TreeEquality)
        };
        var original = new HashSet<int>(workload.Input);
        var single = new HashSet<int>(original) { workload.Edits[0] };
        var batch = new HashSet<int>(original);
        batch.UnionWith(workload.Edits);
        Check(original.Count == CompetitiveSetBenchmarks.Count && single.Count == original.Count + 1 &&
            batch.Count == original.Count + Inputs.EditCount, "Set/absent edit inputs");
        int expectedSum = workload.Input.Aggregate(0, (sum, item) => unchecked(sum + item));
        foreach (var entry in cases)
        {
            CheckSet(entry.Construct(), original, entry.Name + "/construct");
            Check(entry.Lookup() == Inputs.ProbeCount / 2, entry.Name + "/50-percent-hit lookup");
            CheckSet(entry.Snapshot(), single, entry.Name + "/single changed snapshot");
            CheckSet(entry.Batch(), batch, entry.Name + "/16-edit snapshot");
            Check(entry.Enumerate() == expectedSum, entry.Name + "/enumerate");
            Check(entry.Equality(), entry.Name + "/independent equality");
        }
        Check(!ReferenceEquals(workload.BclSet, workload.EqualBclSet), "ImmutableHashSet/independent snapshots");
        Check(!ReferenceEquals(workload.Frozen, workload.EqualFrozen), "FrozenSet/independent snapshots");
        Check(!ReferenceEquals(workload.Persistent, workload.EqualPersistent), "ValueSet/independent snapshots");
        Check(!ReferenceEquals(workload.Hash, workload.EqualHash), "ValueHashSet/independent snapshots");
        Check(!ReferenceEquals(workload.Badeend, workload.EqualBadeend), "Badeend.ValueSet/independent snapshots");
        Check(!ReferenceEquals(workload.Tree, workload.EqualTree), "ImmutableTreeSet/independent snapshots");
        var after = new HashSet<int>(single) { workload.Edits[1] };

        var bclBuilder = workload.BclSet.ToBuilder();
        bclBuilder.Add(workload.Edits[0]);
        var bclBefore = bclBuilder.ToImmutable();
        bclBuilder.Add(workload.Edits[1]);
        CheckSetSnapshots(bclBefore, bclBuilder.ToImmutable(), single, after, "ImmutableHashSet");

        var frozenBuilder = new HashSet<int>(workload.Frozen);
        frozenBuilder.Add(workload.Edits[0]);
        var frozenBefore = frozenBuilder.ToFrozenSet();
        frozenBuilder.Add(workload.Edits[1]);
        CheckSetSnapshots(frozenBefore, frozenBuilder.ToFrozenSet(), single, after, "FrozenSet");

        var persistentBuilder = workload.Persistent.ToBuilder();
        persistentBuilder.Add(workload.Edits[0]);
        var persistentBefore = persistentBuilder.Build();
        persistentBuilder.Add(workload.Edits[1]);
        CheckSetSnapshots(persistentBefore, persistentBuilder.Build(), single, after, "ValueSet");

        var hashBuilder = workload.Hash.ToBuilder();
        hashBuilder.Add(workload.Edits[0]);
        var hashBefore = hashBuilder.Build();
        hashBuilder.Add(workload.Edits[1]);
        CheckSetSnapshots(hashBefore, hashBuilder.Build(), single, after, "ValueHashSet");

        var badeendBuilder = workload.Badeend.ToBuilder();
        badeendBuilder.Add(workload.Edits[0]);
        var badeendBefore = badeendBuilder.ToValueSet();
        badeendBuilder.Add(workload.Edits[1]);
        var badeendAfter = badeendBuilder.Build();
        CheckFrozenBuilder(() => badeendBuilder.Add(workload.Edits[2]), "Badeend.ValueSet");
        CheckSetSnapshots(badeendBefore, badeendAfter, single, after, "Badeend.ValueSet");

        var treeBuilder = workload.Tree.ToBuilder();
        treeBuilder.Add(workload.Edits[0]);
        var treeBefore = treeBuilder.ToImmutable();
        treeBuilder.Add(workload.Edits[1]);
        CheckSetSnapshots(treeBefore, treeBuilder.ToImmutable(), single, after, "ImmutableTreeSet");

        foreach (var source in new (string Name, IEnumerable<int> Items)[]
        {
            ("ImmutableHashSet", workload.BclSet), ("FrozenSet", workload.Frozen),
            ("ValueSet", workload.Persistent), ("ValueHashSet", workload.Hash),
            ("Badeend.ValueSet", workload.Badeend), ("ImmutableTreeSet", workload.Tree)
        })
            CheckSet(source.Items, original, source.Name + "/source preserved");
    }

    private static void CheckSequenceSnapshots(IEnumerable<int> before, IEnumerable<int> after, int[] input, string name)
    {
        int[] expected = (int[])input.Clone();
        expected[0] = -1;
        Check(before.SequenceEqual(expected), name + "/previous builder snapshot preserved");
        expected[0] = -2;
        Check(after.SequenceEqual(expected), name + "/subsequent builder edit");
    }

    private static void CheckSetSnapshots(IEnumerable<int> before, IEnumerable<int> after,
        HashSet<int> expectedBefore, HashSet<int> expectedAfter, string name)
    {
        CheckSet(before, expectedBefore, name + "/previous builder snapshot preserved");
        CheckSet(after, expectedAfter, name + "/subsequent builder edit");
    }

    private static void CheckSet(IEnumerable<int> actual, HashSet<int> expected, string context)
    {
        int[] items = actual.ToArray();
        Check(items.Length == expected.Count && expected.SetEquals(items), context);
    }

    private static void CheckFrozenBuilder(Action edit, string context)
    {
        try { edit(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("Competitive benchmark builder remained mutable after Build: " + context);
    }

    private static void Check(bool condition, string context)
    {
        if (!condition) throw new InvalidOperationException("Competitive benchmark workload mismatch: " + context);
    }
}
