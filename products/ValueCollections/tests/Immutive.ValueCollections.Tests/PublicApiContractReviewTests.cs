using System.Collections;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class PublicApiContractReviewTests
{
    [Fact]
    public void Required_comparers_reject_null_in_conversions_and_specialized_builders()
    {
        var source = new ValueArray<string>(["A"], StringComparer.OrdinalIgnoreCase);
        var priorityQueue = new ValuePriorityQueue<string, int>([("A", 1)]);
        (string Parameter, Action Call)[] calls =
        [
            ("comparer", () => _ = source.ToValueArray(null!)),
            ("comparer", () => _ = source.ToValueList(null!)),
            ("comparer", () => _ = source.ToValueStack(null!)),
            ("comparer", () => _ = source.ToValueQueue(null!)),
            ("comparer", () => _ = source.ToValueDeque(null!)),
            ("orderingComparer", () => _ = priorityQueue.ToValuePriorityQueue(null!)),
            ("keyComparer", () => new ValueMultiMapBuilder<string, string>(keyComparer: null!)),
            ("orderingComparer", () => new ValuePriorityQueueBuilder<string, int>(orderingComparer: null!))
        ];

        foreach (var (parameter, call) in calls) Assert.Throws<ArgumentNullException>(parameter, call);
        Assert.Same(StringComparer.OrdinalIgnoreCase, source.ElementComparer);
        Assert.Equal(new[] { "A" }, source);
        Assert.Equal(("A", 1), priorityQueue.Peek());
    }

    [Fact]
    public void Sequence_constructor_null_inherits_policy_and_explicit_default_resets_it()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        IValueSequence<string> source = new ValueList<string>(["A", "b"], policy);
        (Func<IEnumerable<string>, IValueSequence<string>> Omitted,
            Func<IEnumerable<string>, IEqualityComparer<string>?, IValueSequence<string>> Supplied)[] factories =
        [
            (items => new ValueArray<string>(items), (items, comparer) => new ValueArray<string>(items, comparer)),
            (items => new ValueList<string>(items), (items, comparer) => new ValueList<string>(items, comparer)),
            (items => new ValueStack<string>(items), (items, comparer) => new ValueStack<string>(items, comparer)),
            (items => new ValueQueue<string>(items), (items, comparer) => new ValueQueue<string>(items, comparer)),
            (items => new ValueDeque<string>(items), (items, comparer) => new ValueDeque<string>(items, comparer))
        ];

        foreach (var (omitted, supplied) in factories)
        {
            var inherited = supplied(source, null);
            Assert.Same(policy, omitted(source).ElementComparer);
            Assert.Same(policy, inherited.ElementComparer);
            Assert.True(inherited.Contains("a"));
            var reset = supplied(source, EqualityComparer<string>.Default);
            Assert.Same(EqualityComparer<string>.Default, reset.ElementComparer);
            Assert.False(reset.Contains("a"));
            Assert.Equal(new[] { "A", "b" }, reset);
            Assert.Same(EqualityComparer<string>.Default, supplied(new[] { "A" }, null).ElementComparer);
        }
    }

    [Fact]
    public void Optional_dictionary_and_priority_policies_treat_null_like_omission()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var source = new ValueDictionary<string, string>([new("A", "VALUE")], policy, policy);
        var constructed = new ValueDictionary<string, string>(source, policy, valueComparer: null);
        var converted = source.ToValueDictionary(policy, valueComparer: null);
        Assert.Same(EqualityComparer<string>.Default, constructed.ValueComparer);
        Assert.Same(policy, converted.ValueComparer);
        Assert.Same(policy, new ValueDictionaryBuilder<string, string>(source, keyComparer: null, valueComparer: null).Build().ValueComparer);

        var prioritySource = new ValuePriorityQueue<string, string>([("VALUE", "A")], policy, policy, policy);
        var inherited = new ValuePriorityQueue<string, string>(prioritySource,
            orderingComparer: null, priorityComparer: null, elementComparer: null);
        Assert.Same(policy, inherited.OrderingComparer);
        Assert.Same(policy, inherited.PriorityComparer);
        Assert.Same(policy, inherited.ElementComparer);
        Assert.Equal(prioritySource, inherited);
        var reset = new ValuePriorityQueue<string, string>(prioritySource, StringComparer.Ordinal,
            EqualityComparer<string>.Default, EqualityComparer<string>.Default);
        Assert.Same(StringComparer.Ordinal, reset.OrderingComparer);
        Assert.Same(EqualityComparer<string>.Default, reset.PriorityComparer);
        Assert.Same(EqualityComparer<string>.Default, reset.ElementComparer);
        Assert.NotEqual(prioritySource, reset);

        var flatPairs = new ValueMultiMap<string, string>(source, keyComparer: null, valueComparer: null);
        Assert.Same(EqualityComparer<string>.Default, flatPairs.KeyComparer);
        Assert.Same(EqualityComparer<string>.Default, flatPairs.ValueComparer);
    }

    [Fact]
    public void Required_comparer_arguments_produce_standard_nullable_diagnostics()
    {
        var diagnostics = Compile("""
            public static class Usage
            {
                public static void Read()
                {
                    var items = Array.Empty<int>();
                    _ = items.ToValueArray(null);
                    _ = items.ToValueList(null);
                    _ = items.ToValueStack(null);
                    _ = items.ToValueQueue(null);
                    _ = items.ToValueDeque(null);
                    _ = Array.Empty<(string Element, int Priority)>().ToValuePriorityQueue(null);
                    _ = new ValueMultiMapBuilder<int, string>(keyComparer: null);
                    _ = new ValuePriorityQueueBuilder<string, int>(orderingComparer: null);
                }
            }
            """);

        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal(8, diagnostics.Count(d => d.Id == "CS8625"));
    }

    [Fact]
    public void Specialized_builders_return_concrete_snapshots_unaffected_by_further_edits()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var dequeBuilder = new ValueDeque<string>(["first", "last"], policy).ToBuilder();
        ValueDeque<string> deque = dequeBuilder.Build();
        dequeBuilder.AddFirst("new");
        dequeBuilder.RemoveLast();
        ValueDeque<string> nextDeque = dequeBuilder.Build();
        Assert.Equal(new[] { "first", "last" }, deque);
        Assert.Equal(new[] { "new", "first" }, nextDeque);
        Assert.Same(policy, nextDeque.ElementComparer);

        var mapBuilder = new ValueMultiMap<string, string>([new("A", "one"), new("B", "two")], policy, policy).ToBuilder();
        ValueMultiMap<string, string> map = mapBuilder.Build();
        var originalGroup = map["a"];
        mapBuilder.Add("a", "three");
        mapBuilder.RemoveKey("b");
        ValueMultiMap<string, string> nextMap = mapBuilder.Build();
        Assert.Equal(2, map.Count);
        Assert.Equal(2, map.PairCount);
        Assert.True(originalGroup.SetEquals(["one"]));
        Assert.True(nextMap["a"].SetEquals(["one", "three"]));
        Assert.Single(nextMap);
        Assert.Same(policy, nextMap.KeyComparer);
        Assert.Same(policy, nextMap.ValueComparer);

        var queueBuilder = new ValuePriorityQueue<string, string>(
            [("first", "A"), ("last", "B")], policy, policy, policy).ToBuilder();
        ValuePriorityQueue<string, string> queue = queueBuilder.Build();
        queueBuilder.Enqueue("tie", "a");
        Assert.Equal(("first", "A"), queueBuilder.Dequeue());
        ValuePriorityQueue<string, string> nextQueue = queueBuilder.Build();
        Assert.Equal(new[] { "first", "last" }, queue.Select(x => x.Element));
        Assert.Equal(new[] { "tie", "last" }, nextQueue.Select(x => x.Element));
        Assert.Same(policy, nextQueue.OrderingComparer);
        Assert.Same(policy, nextQueue.PriorityComparer);
        Assert.Same(policy, nextQueue.ElementComparer);
    }

    [Fact]
    public void Priority_buckets_retain_the_first_representative_across_construction_and_updates()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        string firstPriority = new('A', 1);
        string equivalentPriority = new('a', 1);
        string otherPriority = new('B', 1);
        (int Element, string Priority)[] entries =
            [(1, firstPriority), (2, equivalentPriority), (3, otherPriority)];
        var constructed = new ValuePriorityQueue<int, string>(entries, policy, policy);
        var updated = new ValuePriorityQueue<int, string>([], policy, policy);
        var builder = new ValuePriorityQueueBuilder<int, string>(policy, policy);
        foreach (var (element, priority) in entries)
        {
            updated = updated.Enqueue(element, priority);
            builder.Enqueue(element, priority);
        }
        var built = builder.Build();
        var bulk = new ValuePriorityQueue<int, string>([(1, firstPriority)], policy, policy)
            .EnqueueRange([(2, equivalentPriority), (3, otherPriority)]);
        IValuePriorityQueue<int, string>[] snapshots = [constructed, updated, built, bulk];
        (int Element, string Priority)[] expected =
            [(1, firstPriority), (2, firstPriority), (3, otherPriority)];

        foreach (var snapshot in snapshots)
        {
            Assert.Equal(expected, snapshot.ToArray());
            Assert.Same(firstPriority, snapshot.Peek().Priority);
            var afterFirst = snapshot.Dequeue();
            Assert.Same(firstPriority, afterFirst.Peek().Priority);
            var recreated = afterFirst.Dequeue().Enqueue(4, equivalentPriority);
            Assert.Equal(4, recreated.Peek().Element);
            Assert.Same(equivalentPriority, recreated.Peek().Priority);
            Assert.Equal(expected, snapshot.ToArray());
        }

        Assert.Same(firstPriority, builder.Dequeue().Priority);
        Assert.Same(firstPriority, builder.Build().Peek().Priority);
        Assert.Same(firstPriority, builder.Dequeue().Priority);
        builder.Enqueue(4, equivalentPriority);
        Assert.Same(equivalentPriority, builder.Build().Peek().Priority);
        Assert.Equal(expected, built.ToArray());
    }

    [Fact]
    public void Snapshot_enumeration_is_consistent_through_generic_and_nongeneric_views()
    {
        int[] values = [2, 1, 3];
        KeyValuePair<int, string>[] pairs = [new(2, "two"), new(1, "one"), new(3, "three")];
        AssertEnumeration(new ValueArray<int>(values));
        AssertEnumeration(new ValueList<int>(values));
        AssertEnumeration(new ValueStack<int>(values));
        AssertEnumeration(new ValueQueue<int>(values));
        AssertEnumeration(new ValueDeque<int>(values));
        AssertEnumeration(new ValueSet<int>(values));
        AssertEnumeration(new ValueHashSet<int>(values));
        AssertEnumeration(new ValueSortedSet<int>(values));
        AssertEnumeration(new ValueFrozenSet<int>(values));
        AssertEnumeration(new ValueDictionary<int, string>(pairs));
        AssertEnumeration(new ValueHashDictionary<int, string>(pairs));
        AssertEnumeration(new ValueSortedDictionary<int, string>(pairs));
        AssertEnumeration(new ValueSortedArrayDictionary<int, string>(pairs));
        AssertEnumeration(new ValueFrozenDictionary<int, string>(pairs));
        AssertEnumeration(new ValueOrderedDictionary<int, string>(pairs));
        AssertEnumeration(new ValueMultiMap<int, string>(pairs));
        AssertEnumeration(new ValuePriorityQueue<string, int>([("two", 2), ("first", 1), ("tie", 1)]));
        AssertEnumeration(ValueStack<int>.Empty);
        AssertEnumeration(ValueMultiMap<int, string>.Empty);
        AssertEnumeration(ValuePriorityQueue<string, int>.Empty);
    }

    private static void AssertEnumeration<T>(IReadOnlyCollection<T> snapshot)
    {
        var expected = snapshot.ToArray();
        Assert.Equal(snapshot.Count, expected.Length);
        var actual = new List<T>();
        var enumerator = ((IEnumerable)snapshot).GetEnumerator();
        try
        {
            while (enumerator.MoveNext()) actual.Add((T)enumerator.Current!);
        }
        finally
        {
            (enumerator as IDisposable)?.Dispose();
        }
        Assert.Equal(expected, actual);
        using var first = snapshot.GetEnumerator();
        using var second = snapshot.GetEnumerator();
        if (expected.Length != 0)
        {
            Assert.True(first.MoveNext());
            Assert.Equal(expected[0], first.Current);
        }
        foreach (var item in expected)
        {
            Assert.True(second.MoveNext());
            Assert.Equal(item, second.Current);
        }
        Assert.False(second.MoveNext());
        for (int i = 1; i < expected.Length; i++)
        {
            Assert.True(first.MoveNext());
            Assert.Equal(expected[i], first.Current);
        }
        Assert.False(first.MoveNext());
    }

    private static ImmutableArray<Diagnostic> Compile(string body)
    {
        var tree = CSharpSyntaxTree.ParseText("using System;\nusing Immutive.ValueCollections;\n" + body,
            new CSharpParseOptions(LanguageVersion.Preview));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Append(typeof(IValueDeque<>).Assembly.Location)
            .Distinct()
            .Select(path => MetadataReference.CreateFromFile(path));
        return CSharpCompilation.Create("PublicApiNullableContract", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable)).GetDiagnostics();
    }
}
