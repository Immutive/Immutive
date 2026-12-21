using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class MigrationRegressionTests
{
    [Fact]
    public void Multimap_conversion_preserves_value_type_policies_counts_and_snapshot()
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var concrete = new ValueMultiMap<string, string>(
            [new("A", "one"), new("a", "ONE"), new("A", "two"), new("B", "three")], comparer, comparer);
        IValueMultiMap<string, string> source = concrete;

        // These assignments also protect generic inference against a nested IValueSet<T> value type.
        ValueMultiMap<string, string> fromConcrete = concrete.ToValueMultiMap();
        ValueMultiMap<string, string> fromInterface = source.ToValueMultiMap();

        Assert.Same(concrete, fromConcrete);
        Assert.Same(concrete, fromInterface);
        Assert.Same(comparer, fromInterface.KeyComparer);
        Assert.Same(comparer, fromInterface.ValueComparer);
        Assert.Equal(2, fromInterface.Count);
        Assert.Equal(3, fromInterface.PairCount);
        Assert.True(fromInterface.Contains("a", "TWO"));
        Assert.True(fromInterface.Contains("b", "THREE"));

        var empty = new ValueMultiMap<string, string>([], comparer, comparer);
        Assert.Same(empty, empty.ToValueMultiMap());
        Assert.Equal(0, empty.ToValueMultiMap().PairCount);
    }

    [Fact]
    public void Multimap_conversion_changes_only_the_supplied_policy_and_recounts_distinct_pairs()
    {
        IValueMultiMap<string, string> source = new ValueMultiMap<string, string>(
            [new("a", "one"), new("A", "ONE"), new("A", "two")],
            StringComparer.Ordinal, StringComparer.OrdinalIgnoreCase);

        var merged = source.ToValueMultiMap(keyComparer: StringComparer.OrdinalIgnoreCase);
        Assert.Same(StringComparer.OrdinalIgnoreCase, merged.KeyComparer);
        Assert.Same(source.ValueComparer, merged.ValueComparer);
        Assert.Single(merged);
        Assert.Equal(2, merged.PairCount);
        Assert.True(merged.Contains("a", "TWO"));
        Assert.Equal(2, source.Count);
        Assert.Equal(3, source.PairCount);

        var resetValues = source.ToValueMultiMap(valueComparer: EqualityComparer<string>.Default);
        Assert.Same(source.KeyComparer, resetValues.KeyComparer);
        Assert.Same(EqualityComparer<string>.Default, resetValues.ValueComparer);
        Assert.False(resetValues.Contains("a", "ONE"));
        Assert.True(resetValues.Contains("A", "ONE"));
        Assert.Equal(3, resetValues.PairCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Dictionary_conversions_preserve_omitted_value_comparer_and_allow_explicit_default(bool ordered)
    {
        var storedValueComparer = StringComparer.OrdinalIgnoreCase;
        IEnumerable<KeyValuePair<string, string>> source = ordered
            ? new ValueOrderedDictionary<string, string>([new("key", "VALUE")], StringComparer.Ordinal, storedValueComparer)
            : new ValueDictionary<string, string>([new("key", "VALUE")], StringComparer.Ordinal, storedValueComparer);
        var requestedKeyComparer = StringComparer.OrdinalIgnoreCase;

        IReadOnlyDictionary<string, string>[] inherited =
        [
            source.ToValueDictionary(requestedKeyComparer),
            source.ToValueHashDictionary(requestedKeyComparer),
            source.ToValueFrozenDictionary(requestedKeyComparer),
            source.ToValueOrderedDictionary(requestedKeyComparer)
        ];
        foreach (var result in inherited)
        {
            var (keyComparer, valueComparer) = Policies(result);
            Assert.Same(requestedKeyComparer, keyComparer);
            Assert.Same(storedValueComparer, valueComparer);
            Assert.True(valueComparer.Equals("value", result["KEY"]));
        }

        var defaultValueComparer = EqualityComparer<string>.Default;
        IReadOnlyDictionary<string, string>[] reset =
        [
            source.ToValueDictionary(requestedKeyComparer, defaultValueComparer),
            source.ToValueHashDictionary(requestedKeyComparer, defaultValueComparer),
            source.ToValueFrozenDictionary(requestedKeyComparer, defaultValueComparer),
            source.ToValueOrderedDictionary(requestedKeyComparer, defaultValueComparer)
        ];
        foreach (var result in reset)
        {
            var (keyComparer, valueComparer) = Policies(result);
            Assert.Same(requestedKeyComparer, keyComparer);
            Assert.Same(defaultValueComparer, valueComparer);
            Assert.False(valueComparer.Equals("value", result["KEY"]));
        }
    }

    [Fact]
    public void Value_sequence_search_uses_stored_policy_and_standard_list_search_keeps_standard_policy()
    {
        var concrete = new ValueArray<string>(["alpha", "beta", "ALPHA"], StringComparer.OrdinalIgnoreCase);
        IValueList<string> list = concrete;
        IValueSequence<string> sequence = list;

        Assert.True(concrete.Contains("AlPhA"));
        Assert.True(list.Contains("AlPhA"));
        Assert.True(sequence.Contains("AlPhA"));
        Assert.False(sequence.Contains("gamma"));
        Assert.Equal(0, concrete.IndexOf("AlPhA"));
        Assert.Equal(0, list.IndexOf("AlPhA"));
        Assert.Equal(-1, list.IndexOf("gamma"));
        Assert.Equal(new[] { "beta", "ALPHA" }, list.Remove("AlPhA").ToArray());

        // The BCL view retains the IImmutableList comparer contract, including null = Default.
        IImmutableList<string> standard = list;
        bool standardContains = standard.Contains("AlPhA");
        bool enumerableContains = ((IEnumerable<string>)list).Contains("AlPhA");
        Assert.False(standardContains);
        Assert.Equal(-1, standard.IndexOf("AlPhA", 0, standard.Count, null));
        Assert.Equal(0, standard.IndexOf("AlPhA", 0, standard.Count, StringComparer.OrdinalIgnoreCase));
        Assert.False(enumerableContains);
        Assert.Equal(3, list.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bulk_extensions_reject_null_sources_even_for_empty_ranges(bool nonempty)
    {
        int[] items = nonempty ? [1] : [];
        KeyValuePair<int, int>[] pairs = nonempty ? [new(1, 2)] : [];
        (int Element, int Priority)[] entries = nonempty ? [(1, 2)] : [];

        Assert.Throws<ArgumentNullException>("source", () => ValueCollectionExtensions.AddRange((IValueList<int>)null!, items));
        Assert.Throws<ArgumentNullException>("source", () => ValueCollectionExtensions.InsertRange((IValueList<int>)null!, 0, items));
        Assert.Throws<ArgumentNullException>("source", () => ValueCollectionExtensions.RemoveRange((IValueList<int>)null!, 0, 0));
        Assert.Throws<ArgumentNullException>("source", () => ValueCollectionExtensions.AddRange((IValueDictionary<int, int>)null!, pairs));
        Assert.Throws<ArgumentNullException>("source", () => ValueCollectionExtensions.SetItems((IValueDictionary<int, int>)null!, pairs));
        Assert.Throws<ArgumentNullException>("source", () => ValueCollectionExtensions.RemoveRange((IValueDictionary<int, int>)null!, items));
        Assert.Throws<ArgumentNullException>("source", () => ((IValueStack<int>)null!).PushRange(items));
        Assert.Throws<ArgumentNullException>("source", () => ((IValueQueue<int>)null!).EnqueueRange(items));
        Assert.Throws<ArgumentNullException>("value", () => ((IValueMultiMap<int, int>)null!).AddRange(pairs));
        Assert.Throws<ArgumentNullException>("value", () => ((IValuePriorityQueue<int, int>)null!).EnqueueRange(entries));
    }

    [Fact]
    public void Bulk_extensions_reject_null_ranges_and_accept_empty_ranges()
    {
        IValueList<int> list = new ValueArray<int>([1]);
        Assert.Throws<ArgumentNullException>("items", () => ValueCollectionExtensions.AddRange(list, null!));
        Assert.Throws<ArgumentNullException>("items", () => ValueCollectionExtensions.InsertRange(list, 0, null!));
        Assert.Equal(new[] { 1 }, ValueCollectionExtensions.AddRange(list, []).ToArray());
        Assert.Equal(new[] { 1 }, ValueCollectionExtensions.InsertRange(list, 0, []).ToArray());

        IValueDictionary<int, int>[] dictionaries =
        [
            new ValueDictionary<int, int>([new(1, 2)]),
            new ValueHashDictionary<int, int>([new(1, 2)]),
            new ValueSortedDictionary<int, int>([new(1, 2)]),
            new ValueSortedArrayDictionary<int, int>([new(1, 2)]),
            new ValueFrozenDictionary<int, int>([new(1, 2)])
        ];
        foreach (var dictionary in dictionaries)
        {
            Assert.Throws<ArgumentNullException>("items", () => ValueCollectionExtensions.AddRange(dictionary, null!));
            Assert.Throws<ArgumentNullException>("items", () => ValueCollectionExtensions.SetItems(dictionary, null!));
            Assert.Throws<ArgumentNullException>("keys", () => ValueCollectionExtensions.RemoveRange(dictionary, null!));
            Assert.Equal(2, ValueCollectionExtensions.AddRange(dictionary, [])[1]);
            Assert.Equal(2, ValueCollectionExtensions.SetItems(dictionary, [])[1]);
            Assert.Equal(2, ValueCollectionExtensions.RemoveRange(dictionary, [])[1]);
        }

        IValueStack<int> stack = new ValueStack<int>([1]);
        IValueQueue<int> queue = new ValueQueue<int>([1]);
        IValueMultiMap<int, int> multimap = new ValueMultiMap<int, int>([new(1, 2)]);
        IValuePriorityQueue<int, int> priorityQueue = new ValuePriorityQueue<int, int>([(1, 2)]);
        Assert.Throws<ArgumentNullException>("items", () => stack.PushRange(null!));
        Assert.Throws<ArgumentNullException>("items", () => queue.EnqueueRange(null!));
        Assert.Throws<ArgumentNullException>("pairs", () => multimap.AddRange(null!));
        Assert.Throws<ArgumentNullException>("entries", () => priorityQueue.EnqueueRange(null!));
        Assert.Same(stack, stack.PushRange([]));
        Assert.Same(queue, queue.EnqueueRange([]));
        Assert.Equal(1, multimap.AddRange([]).PairCount);
        Assert.Equal((1, 2), priorityQueue.EnqueueRange([]).Peek());
    }

    [Fact]
    public void Specialized_try_operations_return_defaults_on_failure_and_preserve_snapshots()
    {
        IValueDeque<string> emptyDeque = ValueDeque<string>.Empty;
        Assert.False(emptyDeque.TryRemoveFirst(out var absentFirst, out var sameFirst));
        Assert.Null(absentFirst);
        Assert.Same(emptyDeque, sameFirst);
        Assert.False(emptyDeque.TryRemoveLast(out var absentLast, out var sameLast));
        Assert.Null(absentLast);
        Assert.Same(emptyDeque, sameLast);

        IValueDeque<string> deque = new ValueDeque<string>(["first", "last"]);
        Assert.True(deque.TryRemoveFirst(out var first, out var afterFirst));
        Assert.Equal("first", first);
        Assert.Equal("last", afterFirst.PeekFirst());
        Assert.True(deque.TryRemoveLast(out var last, out var afterLast));
        Assert.Equal("last", last);
        Assert.Equal("first", afterLast.PeekLast());
        Assert.Equal(2, deque.Count);

        IValuePriorityQueue<string, string> emptyQueue = ValuePriorityQueue<string, string>.Empty;
        Assert.False(emptyQueue.TryDequeue(out var absentElement, out var absentPriority, out var sameQueue));
        Assert.Null(absentElement);
        Assert.Null(absentPriority);
        Assert.Same(emptyQueue, sameQueue);

        IValuePriorityQueue<string, int> queue = new ValuePriorityQueue<string, int>([("later", 2), ("first", 1), ("tie", 1)]);
        Assert.True(queue.TryDequeue(out var element, out var priority, out var remaining));
        Assert.Equal("first", element);
        Assert.Equal(1, priority);
        Assert.Equal(("tie", 1), remaining.Peek());
        Assert.Equal(3, queue.Count);

        IValuePriorityQueue<int, int> emptyValues = ValuePriorityQueue<int, int>.Empty;
        Assert.False(emptyValues.TryDequeue(out var absentValue, out var absentValuePriority, out var sameValues));
        Assert.Equal(0, absentValue);
        Assert.Equal(0, absentValuePriority);
        Assert.Same(emptyValues, sameValues);

        IValueDeque<string?> nullableDeque = new ValueDeque<string?>([null]);
        Assert.True(nullableDeque.TryRemoveFirst(out var nullableItem, out _));
        Assert.Null(nullableItem);
        IValuePriorityQueue<string?, int> nullableQueue = new ValuePriorityQueue<string?, int>([(null, 1)]);
        Assert.True(nullableQueue.TryDequeue(out var nullableElement, out _, out _));
        Assert.Null(nullableElement);
    }

    [Fact]
    public void Try_output_nullability_supports_success_branches_and_reports_unchecked_dereferences()
    {
        var success = Compile("""
            public static class CheckedUsage
            {
                public static void Read(IValueDeque<string> deque, IValuePriorityQueue<string, string> queue)
                {
                    if (deque.TryRemoveFirst(out var first, out var afterFirst)) { _ = first.Length; _ = afterFirst.Count; }
                    if (deque.TryRemoveLast(out var last, out var afterLast)) { _ = last.Length; _ = afterLast.Count; }
                    if (queue.TryDequeue(out var element, out var priority, out var rest))
                    { _ = element.Length; _ = priority.Length; _ = rest.Count; }
                }
            }
            """);
        Assert.Empty(success.Where(d => d.Severity is DiagnosticSeverity.Warning or DiagnosticSeverity.Error));

        var uncheckedUsage = Compile("""
            public static class UncheckedUsage
            {
                public static void Read(IValueDeque<string> deque, IValuePriorityQueue<string, string> queue)
                {
                    deque.TryRemoveFirst(out var first, out _); _ = first.Length;
                    deque.TryRemoveLast(out var last, out _); _ = last.Length;
                    queue.TryDequeue(out var element, out var priority, out _);
                    _ = element.Length; _ = priority.Length;
                }
            }
            """);
        Assert.Empty(uncheckedUsage.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal(4, uncheckedUsage.Count(d => d.Id == "CS8602"));

        var nullableElements = Compile("""
            public static class NullableElements
            {
                public static void Read(IValueDeque<string?> deque, IValuePriorityQueue<string?, string> queue)
                {
                    if (deque.TryRemoveFirst(out var first, out _)) _ = first.Length;
                    if (queue.TryDequeue(out var element, out var priority, out _))
                    { _ = element.Length; _ = priority.Length; }
                }
            }
            """);
        Assert.Empty(nullableElements.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal(2, nullableElements.Count(d => d.Id == "CS8602"));
    }

    private static (IEqualityComparer<string> Keys, IEqualityComparer<string> Values) Policies(
        IReadOnlyDictionary<string, string> dictionary) => dictionary switch
    {
        IValueDictionary<string, string> value => (value.KeyComparer, value.ValueComparer),
        IValueOrderedDictionary<string, string> value => (value.KeyComparer, value.ValueComparer),
        _ => throw new ArgumentException("Expected a value dictionary.", nameof(dictionary))
    };

    private static ImmutableArray<Diagnostic> Compile(string body)
    {
        var source = "using Immutive.ValueCollections;\n" + body;
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Append(typeof(IValueDeque<>).Assembly.Location)
            .Distinct()
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("MigrationNullableContract", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        return compilation.GetDiagnostics();
    }
}
