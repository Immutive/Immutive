using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class ExternalCollectionContractTests
{
    private static readonly StringComparer KeyPolicy = StringComparer.OrdinalIgnoreCase;
    private static readonly StringComparer ValuePolicy = StringComparer.InvariantCultureIgnoreCase;

    [Fact]
    public void UnknownListDoesNotNeedToBeEnumerated()
    {
        // Every member delegates to the inner list. Any access would fail on this probe.
        IValueList<int> probe = new ExternalList<int>(null!);
        Assert.False(probe.TryGetSpan(out var span));
        Assert.True(span.IsEmpty);
    }

    [Fact]
    public void External_list_bulk_extensions_preserve_positions_policies_and_snapshots()
    {
        var source = ListSource();
        int originalHash = source.GetHashCode();
        var appendedInput = new ProbeEnumerable<string>(["E", "f"]);
        var appended = ValueCollectionExtensions.AddRange(source, appendedInput);
        AssertList(appended, ["A", "b", "c", "d", "E", "f"]);
        AssertConsumed(appendedInput, 2);

        var insertedInput = new ProbeEnumerable<string>(["x", "Y"]);
        var inserted = ValueCollectionExtensions.InsertRange(source, 1, insertedInput);
        AssertList(inserted, ["A", "x", "Y", "b", "c", "d"]);
        AssertConsumed(insertedInput, 2);
        AssertList(ValueCollectionExtensions.RemoveRange(inserted, 1, 2), ["A", "b", "c", "d"]);
        AssertList(ValueCollectionExtensions.RemoveRange(source, 1, 2), ["A", "d"]);
        var emptyInput = new ProbeEnumerable<string>([]);
        AssertList(ValueCollectionExtensions.AddRange(source, emptyInput), ["A", "b", "c", "d"]);
        AssertConsumed(emptyInput, 0);
        AssertList(ValueCollectionExtensions.InsertRange(source, source.Count, Array.Empty<string>()), ["A", "b", "c", "d"]);
        AssertList(ValueCollectionExtensions.RemoveRange(source, source.Count, 0), ["A", "b", "c", "d"]);

        // Enumerating the original snapshot as input must not observe the new snapshots.
        AssertList(ValueCollectionExtensions.AddRange(source, source), ["A", "b", "c", "d", "A", "b", "c", "d"]);
        AssertList(ValueCollectionExtensions.InsertRange(source, 2, source), ["A", "b", "A", "b", "c", "d", "c", "d"]);
        AssertList(source, ["A", "b", "c", "d"]);
        Assert.Equal(originalHash, source.GetHashCode());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    [InlineData(int.MaxValue)]
    public void External_list_insert_validates_the_index_before_enumerating_even_empty_input(int index)
    {
        var input = new ProbeEnumerable<string>([]);
        var error = Assert.Throws<ArgumentOutOfRangeException>(() =>
            ValueCollectionExtensions.InsertRange(ListSource(), index, input));
        Assert.Equal("index", error.ParamName);
        Assert.Equal(0, input.Enumerations);
    }

    [Fact]
    public void External_list_remove_validates_empty_and_overflow_sized_ranges()
    {
        var source = ListSource();
        foreach (var (index, count) in new[] { (-1, 0), (0, -1), (5, 0), (3, 2), (0, int.MaxValue), (int.MaxValue, 1) })
            Assert.Throws<ArgumentOutOfRangeException>(() => ValueCollectionExtensions.RemoveRange(source, index, count));
        AssertList(source, ["A", "b", "c", "d"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void External_list_bulk_failure_disposes_input_and_preserves_the_source(bool insert)
    {
        var source = ListSource();
        int originalHash = source.GetHashCode();
        var failure = new InvalidOperationException("Input enumeration failed.");
        var input = new ProbeEnumerable<string>(["new"], failure);
        var actual = Assert.Throws<InvalidOperationException>(() =>
        {
            if (insert) _ = ValueCollectionExtensions.InsertRange(source, 2, input);
            else _ = ValueCollectionExtensions.AddRange(source, input);
        });
        Assert.Same(failure, actual);
        AssertConsumed(input, 1);
        AssertList(source, ["A", "b", "c", "d"]);
        Assert.Equal(originalHash, source.GetHashCode());
        AssertList(ValueCollectionExtensions.AddRange(source, new[] { "recovered" }), ["A", "b", "c", "d", "recovered"]);
    }

    [Fact]
    public void External_dictionary_bulk_extensions_use_the_source_comparers_and_input_order()
    {
        var source = DictionarySource();
        int originalHash = source.GetHashCode();
        var originalPairs = source.ToArray();
        var keys = source.Keys;
        var values = source.Values;
        var originalKeys = keys.ToArray();
        var originalValues = values.ToArray();

        var additions = new ProbeEnumerable<KeyValuePair<string, string>>([new("a", "ONE"), new("D", "Four")]);
        var added = ValueCollectionExtensions.AddRange(source, additions);
        AssertConsumed(additions, 2);
        AssertMap(added, new("A", "One"), new("b", "Two"), new("C", "Three"), new("D", "Four"));
        Assert.True(added.TryGetKey("a", out var representative));
        Assert.Equal("A", representative);

        var replacements = new ProbeEnumerable<KeyValuePair<string, string>>([new("a", "first"), new("D", "Four"), new("A", "last")]);
        var replaced = ValueCollectionExtensions.SetItems(source, replacements);
        AssertConsumed(replacements, 3);
        AssertMap(replaced, new("A", "last"), new("b", "Two"), new("C", "Three"), new("D", "Four"));

        var removals = new ProbeEnumerable<string>(["B", "b", "missing"]);
        var removed = ValueCollectionExtensions.RemoveRange(source, removals);
        AssertConsumed(removals, 3);
        AssertMap(removed, new("A", "One"), new("C", "Three"));
        AssertMap(ValueCollectionExtensions.AddRange(source, Array.Empty<KeyValuePair<string, string>>()), new("A", "One"), new("b", "Two"), new("C", "Three"));
        AssertMap(ValueCollectionExtensions.SetItems(source, Array.Empty<KeyValuePair<string, string>>()), new("A", "One"), new("b", "Two"), new("C", "Three"));
        AssertMap(ValueCollectionExtensions.RemoveRange(source, Array.Empty<string>()), new("A", "One"), new("b", "Two"), new("C", "Three"));
        AssertMap(ValueCollectionExtensions.AddRange(source, source), new("A", "One"), new("b", "Two"), new("C", "Three"));
        Assert.Empty(ValueCollectionExtensions.RemoveRange(source, source.Keys));

        AssertMap(source, new("A", "One"), new("b", "Two"), new("C", "Three"));
        Assert.Equal(originalPairs, source.ToArray());
        Assert.Equal(originalKeys, keys.ToArray());
        Assert.Equal(originalValues, values.ToArray());
        Assert.Equal(originalHash, source.GetHashCode());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void External_dictionary_bulk_failure_disposes_input_and_preserves_the_source(int operation)
    {
        var source = DictionarySource();
        int originalHash = source.GetHashCode();
        var failure = new InvalidOperationException("Input enumeration failed.");
        var pairs = new ProbeEnumerable<KeyValuePair<string, string>>([new("D", "Four")], failure);
        var keys = new ProbeEnumerable<string>(["a"], failure);
        var actual = Assert.Throws<InvalidOperationException>(() =>
        {
            if (operation == 0) _ = ValueCollectionExtensions.AddRange(source, pairs);
            else if (operation == 1) _ = ValueCollectionExtensions.SetItems(source, pairs);
            else _ = ValueCollectionExtensions.RemoveRange(source, keys);
        });
        Assert.Same(failure, actual);
        if (operation == 2) AssertConsumed(keys, 1);
        else AssertConsumed(pairs, 1);
        AssertMap(source, new("A", "One"), new("b", "Two"), new("C", "Three"));
        Assert.Equal(originalHash, source.GetHashCode());
        AssertMap(ValueCollectionExtensions.SetItems(source, new[] { new KeyValuePair<string, string>("a", "recovered") }),
            new("A", "recovered"), new("b", "Two"), new("C", "Three"));
    }

    [Fact]
    public void External_dictionary_add_conflict_disposes_input_without_changing_retained_snapshots()
    {
        var source = DictionarySource();
        int originalHash = source.GetHashCode();
        var input = new ProbeEnumerable<KeyValuePair<string, string>>([new("D", "Four"), new("a", "different"), new("E", "Five")]);
        Assert.Throws<ArgumentException>(() => ValueCollectionExtensions.AddRange(source, input));
        AssertConsumed(input, 2);
        AssertMap(source, new("A", "One"), new("b", "Two"), new("C", "Three"));
        Assert.Equal(originalHash, source.GetHashCode());
    }

    [Fact]
    public void Bulk_extensions_validate_public_null_arguments_for_external_sources()
    {
        var list = ListSource();
        var map = DictionarySource();
        (string Name, Action Call)[] cases =
        [
            ("source", () => _ = ValueCollectionExtensions.AddRange((IValueList<string>)null!, Array.Empty<string>())),
            ("source", () => _ = ValueCollectionExtensions.InsertRange((IValueList<string>)null!, 0, Array.Empty<string>())),
            ("source", () => _ = ValueCollectionExtensions.RemoveRange((IValueList<string>)null!, 0, 0)),
            ("items", () => _ = ValueCollectionExtensions.AddRange(list, null!)),
            ("items", () => _ = ValueCollectionExtensions.InsertRange(list, 0, null!)),
            ("source", () => _ = ValueCollectionExtensions.AddRange((IValueDictionary<string, string>)null!, Array.Empty<KeyValuePair<string, string>>())),
            ("source", () => _ = ValueCollectionExtensions.SetItems((IValueDictionary<string, string>)null!, Array.Empty<KeyValuePair<string, string>>())),
            ("source", () => _ = ValueCollectionExtensions.RemoveRange((IValueDictionary<string, string>)null!, Array.Empty<string>())),
            ("items", () => _ = ValueCollectionExtensions.AddRange(map, null!)),
            ("items", () => _ = ValueCollectionExtensions.SetItems(map, null!)),
            ("keys", () => _ = ValueCollectionExtensions.RemoveRange(map, null!))
        ];
        foreach (var test in cases)
            Assert.Equal(test.Name, Assert.Throws<ArgumentNullException>(test.Call).ParamName);
    }

    [Fact]
    public void External_dictionary_conversions_preserve_distinct_key_and_value_policies()
    {
        var source = DictionarySource();
        // An unsorted source has no ordering contract. Custom equality therefore
        // requires an explicit compatible ordering, even for a StringComparer.
        Assert.Throws<NotSupportedException>(() => source.ToValueSortedDictionary());
        Assert.Throws<NotSupportedException>(() => source.ToValueSortedArrayDictionary());
        IValueDictionary<string, string>[] inherited =
        [
            source.ToValueDictionary(), source.ToValueHashDictionary(), source.ToValueFrozenDictionary(),
            source.ToValueSortedDictionary(KeyPolicy), source.ToValueSortedArrayDictionary(KeyPolicy)
        ];
        foreach (var result in inherited)
        {
            AssertMap(result, new("A", "One"), new("b", "Two"), new("C", "Three"));
            Assert.True(result.Equals(source));
            Assert.True(source.Equals(result));
            Assert.Equal(source.GetHashCode(), result.GetHashCode());
        }

        IValueDictionary<string, string>[] changedKeys =
        [
            source.ToValueDictionary(StringComparer.Ordinal),
            source.ToValueHashDictionary(StringComparer.Ordinal),
            source.ToValueFrozenDictionary(StringComparer.Ordinal)
        ];
        foreach (var result in changedKeys)
        {
            Assert.Same(StringComparer.Ordinal, result.KeyComparer);
            Assert.Same(ValuePolicy, result.ValueComparer);
            bool containsLowercaseKey = result.ContainsKey("a");
            Assert.False(containsLowercaseKey);
            Assert.Equal("One", result["A"]);
        }
        var ordered = source.ToValueOrderedDictionary();
        Assert.Same(KeyPolicy, ordered.KeyComparer);
        Assert.Same(ValuePolicy, ordered.ValueComparer);
        Assert.Equal(source.ToArray(), ordered.ToArray());
        var changedOrdered = source.ToValueOrderedDictionary(StringComparer.Ordinal);
        Assert.Same(StringComparer.Ordinal, changedOrdered.KeyComparer);
        Assert.Same(ValuePolicy, changedOrdered.ValueComparer);
    }

    private static ExternalList<string> ListSource()
        => new(new ValueArray<string>(["A", "b", "c", "d"], KeyPolicy));

    private static ExternalDictionary<string, string> DictionarySource()
        => new(new ValueDictionary<string, string>([new("A", "One"), new("b", "Two"), new("C", "Three")], KeyPolicy, ValuePolicy));

    private static void AssertList(IValueList<string> actual, string[] expected)
    {
        Assert.Equal(expected, actual.ToArray());
        Assert.Same(KeyPolicy, actual.ElementComparer);
    }

    private static void AssertMap(IValueDictionary<string, string> actual, params KeyValuePair<string, string>[] expected)
    {
        Assert.Equal(expected.Length, actual.Count);
        Assert.Same(KeyPolicy, actual.KeyComparer);
        Assert.Same(ValuePolicy, actual.ValueComparer);
        foreach (var pair in expected) Assert.Equal(pair.Value, actual[pair.Key]);
    }

    private static void AssertConsumed<T>(ProbeEnumerable<T> input, int yielded)
    {
        Assert.Equal(1, input.Enumerations);
        Assert.Equal(yielded, input.Yielded);
        Assert.Equal(1, input.Disposals);
    }

    private sealed class ProbeEnumerable<T>(IEnumerable<T> items, Exception? failure = null) : IEnumerable<T>
    {
        public int Enumerations { get; private set; }
        public int Yielded { get; private set; }
        public int Disposals { get; private set; }
        public IEnumerator<T> GetEnumerator()
        {
            if (++Enumerations != 1) throw new InvalidOperationException("Input enumerated more than once.");
            return Enumerate();
        }
        private IEnumerator<T> Enumerate()
        {
            try
            {
                foreach (var item in items) { Yielded++; yield return item; }
                if (failure is not null) throw failure;
            }
            finally { Disposals++; }
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Each wrapper implements the entire immutable contract. Single and bulk updates
    // retain the wrapper, comparison policies, and the original immutable snapshot.
    private sealed class ExternalList<T>(IValueList<T> inner) : IValueList<T>
    {
        public int Count => inner.Count;
        public T this[int index] => inner[index];
        public IEqualityComparer<T> ElementComparer => inner.ElementComparer;
        public IValueList<T> Add(T item) => Wrap(inner.Add(item));
        public IValueList<T> AddRange(IEnumerable<T> items) => Wrap(inner.AddRange(items));
        public IValueList<T> Insert(int index, T item) => Wrap(inner.Insert(index, item));
        public IValueList<T> InsertRange(int index, IEnumerable<T> items) => Wrap(inner.InsertRange(index, items));
        public IValueList<T> Remove(T value, IEqualityComparer<T>? comparer) => Wrap(inner.Remove(value, comparer));
        public IValueList<T> RemoveAll(Predicate<T> match) => Wrap(inner.RemoveAll(match));
        public IValueList<T> RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? comparer) => Wrap(inner.RemoveRange(items, comparer));
        public IValueList<T> RemoveRange(int index, int count) => Wrap(inner.RemoveRange(index, count));
        public IValueList<T> RemoveAt(int index) => Wrap(inner.RemoveAt(index));
        public IValueList<T> SetItem(int index, T item) => Wrap(inner.SetItem(index, item));
        public IValueList<T> Replace(T oldValue, T newValue, IEqualityComparer<T>? comparer) => Wrap(inner.Replace(oldValue, newValue, comparer));
        public IValueList<T> Clear() => Wrap(inner.Clear());
        private static IValueList<T> Wrap(IValueList<T> value) => new ExternalList<T>(value);
        public int IndexOf(T item, int index, int count, IEqualityComparer<T>? comparer) => inner.IndexOf(item, index, count, comparer);
        public int LastIndexOf(T item, int index, int count, IEqualityComparer<T>? comparer) => inner.LastIndexOf(item, index, count, comparer);
        IImmutableList<T> IImmutableList<T>.Add(T item) => Add(item);
        IImmutableList<T> IImmutableList<T>.AddRange(IEnumerable<T> items) => AddRange(items);
        IImmutableList<T> IImmutableList<T>.Insert(int index, T item) => Insert(index, item);
        IImmutableList<T> IImmutableList<T>.InsertRange(int index, IEnumerable<T> items) => InsertRange(index, items);
        IImmutableList<T> IImmutableList<T>.Remove(T value, IEqualityComparer<T>? comparer) => Remove(value, comparer);
        IImmutableList<T> IImmutableList<T>.RemoveAll(Predicate<T> match) => RemoveAll(match);
        IImmutableList<T> IImmutableList<T>.RemoveRange(IEnumerable<T> items, IEqualityComparer<T>? comparer) => RemoveRange(items, comparer);
        IImmutableList<T> IImmutableList<T>.RemoveRange(int index, int count) => RemoveRange(index, count);
        IImmutableList<T> IImmutableList<T>.RemoveAt(int index) => RemoveAt(index);
        IImmutableList<T> IImmutableList<T>.SetItem(int index, T item) => SetItem(index, item);
        IImmutableList<T> IImmutableList<T>.Replace(T oldValue, T newValue, IEqualityComparer<T>? comparer) => Replace(oldValue, newValue, comparer);
        IImmutableList<T> IImmutableList<T>.Clear() => Clear();
        public bool Equals(IValueList<T>? other) => inner.Equals(other);
        public override bool Equals(object? other) => other is IValueList<T> list && Equals(list);
        public override int GetHashCode() => inner.GetHashCode();
        public IEnumerator<T> GetEnumerator() => inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ExternalDictionary<TKey, TValue>(IValueDictionary<TKey, TValue> inner)
        : IValueDictionary<TKey, TValue> where TKey : notnull
    {
        public int Count => inner.Count;
        public TValue this[TKey key] => inner[key];
        public IEnumerable<TKey> Keys => inner.Keys;
        public IEnumerable<TValue> Values => inner.Values;
        public IEqualityComparer<TKey> KeyComparer => inner.KeyComparer;
        public IEqualityComparer<TValue> ValueComparer => inner.ValueComparer;
        public bool ContainsKey(TKey key) => inner.ContainsKey(key);
        public bool Contains(KeyValuePair<TKey, TValue> pair) => inner.Contains(pair);
        public bool TryGetKey(TKey equalKey, out TKey actualKey) => inner.TryGetKey(equalKey, out actualKey);
        public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) => inner.TryGetValue(key, out value);
#if NETFRAMEWORK
        bool IReadOnlyDictionary<TKey, TValue>.TryGetValue(TKey key, out TValue value) => TryGetValue(key, out value!);
#endif
        public IValueDictionary<TKey, TValue> Add(TKey key, TValue value) => Wrap(inner.Add(key, value));
        public IValueDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> items) => Wrap(inner.AddRange(items));
        public IValueDictionary<TKey, TValue> SetItem(TKey key, TValue value) => Wrap(inner.SetItem(key, value));
        public IValueDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) => Wrap(inner.SetItems(items));
        public IValueDictionary<TKey, TValue> Remove(TKey key) => Wrap(inner.Remove(key));
        public IValueDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys) => Wrap(inner.RemoveRange(keys));
        public IValueDictionary<TKey, TValue> Clear() => Wrap(inner.Clear());
        private static IValueDictionary<TKey, TValue> Wrap(IValueDictionary<TKey, TValue> value)
            => new ExternalDictionary<TKey, TValue>(value);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => AddRange(pairs);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> items) => SetItems(items);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys) => RemoveRange(keys);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Clear() => Clear();
        public bool Equals(IValueDictionary<TKey, TValue>? other) => inner.Equals(other);
        public override bool Equals(object? other) => other is IValueDictionary<TKey, TValue> map && Equals(map);
        public override int GetHashCode() => inner.GetHashCode();
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
