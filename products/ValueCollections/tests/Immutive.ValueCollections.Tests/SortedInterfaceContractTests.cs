using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class SortedInterfaceContractTests
{
    private static readonly StringComparer KeyPolicy = StringComparer.OrdinalIgnoreCase;
    private static readonly StringComparer ValuePolicy = StringComparer.Ordinal;

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Dictionary_updates_preserve_sorted_contract_through_each_interface(bool array, bool descending, bool external)
    {
        var ordering = Order(descending);
        KeyValuePair<string, string>[] pairs = [new("b", "B"), new("A", "A"), new("c", "C")];
        IValueSortedDictionary<string, string> source = array
            ? new ValueSortedArrayDictionary<string, string>(pairs, ordering, KeyPolicy, ValuePolicy)
            : new ValueSortedDictionary<string, string>(pairs, ordering, KeyPolicy, ValuePolicy);
        if (external) source = new ExternalSortedMap<string, string>(source);
        IValueDictionary<string, string> value = source;
        IImmutableDictionary<string, string> standard = source;
        int originalHash = source.GetHashCode();

        IValueSortedDictionary<string, string>[] sortedResults =
        [
            source.Add("d", "D"), source.AddRange([new("d", "D"), new("e", "E")]),
            source.SetItem("b", "changed"), source.SetItems([new("b", "changed"), new("d", "D")]),
            source.Remove("a"), source.RemoveRange(["a", "C"]), source.Clear()
        ];
        object[][] results =
        [
            sortedResults,
            [value.Add("d", "D"), value.AddRange([new("d", "D"), new("e", "E")]),
             value.SetItem("b", "changed"), value.SetItems([new("b", "changed"), new("d", "D")]),
             value.Remove("a"), value.RemoveRange(["a", "C"]), value.Clear()],
            [standard.Add("d", "D"), standard.AddRange([new("d", "D"), new("e", "E")]),
             standard.SetItem("b", "changed"), standard.SetItems([new("b", "changed"), new("d", "D")]),
             standard.Remove("a"), standard.RemoveRange(["a", "C"]), standard.Clear()]
        ];
        KeyValuePair<string, string>[][] expected =
        [
            [.. pairs, new("d", "D")],
            [.. pairs, new("d", "D"), new("e", "E")],
            [new("A", "A"), new("b", "changed"), new("c", "C")],
            [new("A", "A"), new("b", "changed"), new("c", "C"), new("d", "D")],
            [new("b", "B"), new("c", "C")],
            [new("b", "B")],
            []
        ];
        foreach (var path in results)
        for (int i = 0; i < path.Length; i++)
            AssertMap(path[i], expected[i], ordering, KeyPolicy, ValuePolicy);

        AssertMap(source, pairs, ordering, KeyPolicy, ValuePolicy);
        Assert.Equal(originalHash, source.GetHashCode());
        AssertMap(source.Add("a", "A"), pairs, ordering, KeyPolicy, ValuePolicy);
        Assert.Throws<ArgumentException>(() => source.Add("a", "conflict"));
        Assert.True(standard.Contains(new KeyValuePair<string, string>("a", "A")));
        Assert.True(standard.TryGetKey("a", out var representative));
        Assert.Equal("A", representative);
        Assert.False(source.Equals(null));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Set_updates_preserve_sorted_contract_through_each_interface(bool descending, bool external)
    {
        var ordering = Order(descending);
        string[] items = ["b", "A", "c"];
        IValueSortedSet<string> source = new ValueSortedSet<string>(items, ordering, KeyPolicy);
        if (external) source = new ExternalSortedSet<string>(source);
        IValueSet<string> value = source;
        IImmutableSet<string> standard = source;
        int originalHash = source.GetHashCode();

        IValueSortedSet<string>[] sortedResults =
        [
            source.Add("d"), source.Remove("a"), source.Union(["A", "d", "D"]),
            source.Intersect(["B", "a", "missing"]), source.Except(["a", "missing"]),
            source.SymmetricExcept(["B", "d", "D"]), source.Clear()
        ];
        object[][] results =
        [
            sortedResults,
            [value.Add("d"), value.Remove("a"), value.Union(["A", "d", "D"]),
             value.Intersect(["B", "a", "missing"]), value.Except(["a", "missing"]),
             value.SymmetricExcept(["B", "d", "D"]), value.Clear()],
            [standard.Add("d"), standard.Remove("a"), standard.Union(["A", "d", "D"]),
             standard.Intersect(["B", "a", "missing"]), standard.Except(["a", "missing"]),
             standard.SymmetricExcept(["B", "d", "D"]), standard.Clear()]
        ];
        string[][] expected = [["A", "b", "c", "d"], ["b", "c"], ["A", "b", "c", "d"],
            ["A", "b"], ["b", "c"], ["A", "c", "d"], []];
        foreach (var path in results)
        for (int i = 0; i < path.Length; i++)
            AssertSet(path[i], expected[i], ordering, KeyPolicy);

        AssertSet(source, items, ordering, KeyPolicy);
        Assert.Equal(originalHash, source.GetHashCode());
        AssertSet(source.Add("a"), items, ordering, KeyPolicy);
        Assert.True(standard.TryGetValue("a", out var representative));
        Assert.Equal("A", representative);
        Assert.False(source.Equals(null));
    }

    [Fact]
    public void Sorted_interfaces_keep_the_same_unordered_equality_domain_as_other_storage()
    {
        KeyValuePair<string, string>[] pairs = [new("A", "X"), new("b", "Y")];
        KeyValuePair<string, string>[] equivalent = [new("B", "y"), new("a", "x")];
        var reverse = Order(true);
        IValueDictionary<string, string>[] maps =
        [
            new ValueHashDictionary<string, string>(pairs, KeyPolicy, KeyPolicy),
            new ValueSortedDictionary<string, string>(equivalent, reverse, KeyPolicy, KeyPolicy),
            new ValueSortedArrayDictionary<string, string>(pairs, KeyPolicy, KeyPolicy, KeyPolicy),
            new ExternalSortedMap<string, string>(new ValueSortedDictionary<string, string>(pairs, KeyPolicy, KeyPolicy, KeyPolicy))
        ];
        foreach (var left in maps)
        foreach (var right in maps)
        {
            Assert.True(left.Equals(right));
            Assert.True(((object)left).Equals(right));
            Assert.Equal(left.GetHashCode(), right.GetHashCode());
        }

        IValueSet<string>[] sets =
        [
            new ValueHashSet<string>(["A", "b"], KeyPolicy),
            new ValueSortedSet<string>(["B", "a"], reverse, KeyPolicy),
            new ExternalSortedSet<string>(new ValueSortedSet<string>(["A", "b"], KeyPolicy, KeyPolicy))
        ];
        foreach (var left in sets)
        foreach (var right in sets)
        {
            Assert.True(left.Equals(right));
            Assert.True(((object)left).Equals(right));
            Assert.Equal(left.GetHashCode(), right.GetHashCode());
        }
    }

    [Fact]
    public void Collection_expressions_create_sorted_interfaces_and_copy_the_inputs()
    {
        IValueSortedSet<int> set = [3, 1, 3, 2];
        IValueSortedSet<int> emptySet = [];
        IValueSortedDictionary<int, string> map = [new(3, "c"), new(1, "a"), new(2, "b"), new(1, "a")];
        IValueSortedDictionary<int, string> emptyMap = [];
        Assert.Equal(new[] { 1, 2, 3 }, set.ToArray());
        Assert.Equal(new[] { 1, 2, 3 }, map.Keys.ToArray());
        Assert.Equal(new[] { "a", "b", "c" }, map.Values.ToArray());
        Assert.Same(ValueSortedSet<int>.Empty, emptySet);
        Assert.Same(ValueSortedDictionary<int, string>.Empty, emptyMap);

        int[] items = [2, 1];
        KeyValuePair<int, string>[] pairs = [new(2, "b"), new(1, "a")];
        var copiedSet = ValueCollectionFactories.CreateIValueSortedSet<int>(items);
        var copiedMap = ValueCollectionFactories.CreateIValueSortedDictionary<int, string>(pairs);
        items[0] = 9;
        pairs[0] = new(9, "changed");
        Assert.Equal(new[] { 1, 2 }, copiedSet.ToArray());
        Assert.Equal(new[] { 1, 2 }, copiedMap.Keys.ToArray());
        Assert.Equal("b", copiedMap[2]);
    }

    [Fact]
    public void External_sorted_dictionary_policies_survive_conversions_and_builders()
    {
        var ordering = Order(true);
        KeyValuePair<string, string>[] pairs = [new("b", "B"), new("A", "A"), new("c", "C")];
        var array = new ValueSortedArrayDictionary<string, string>(pairs, ordering, KeyPolicy, ValuePolicy);
        IValueSortedDictionary<string, string> source = new ExternalSortedMap<string, string>(array);
        AssertMap(source.ToValueSortedDictionary(), pairs, ordering, KeyPolicy, ValuePolicy);
        AssertMap(source.ToValueSortedArrayDictionary(), pairs, ordering, KeyPolicy, ValuePolicy);
        AssertMap(source.ToValueSortedDictionary(KeyPolicy), pairs, KeyPolicy, KeyPolicy, ValuePolicy);
        AssertMap(source.ToValueSortedArrayDictionary(KeyPolicy), pairs, KeyPolicy, KeyPolicy, ValuePolicy);

        var selected = source.ToBuilder();
        Assert.Equal(ValueDictionaryStorage.Sorted, selected.Storage);
        Assert.Equal(ValueDictionaryStorage.SortedArray, array.ToBuilder().Storage);
        ValueDictionaryBuilder<string, string>[] builders =
        [
            selected,
            new(source, ValueDictionaryStorage.Sorted),
            new(source, ValueDictionaryStorage.SortedArray)
        ];
        foreach (var builder in builders)
        {
            var snapshot = builder.Build();
            AssertMap(snapshot, pairs, ordering, KeyPolicy, ValuePolicy);
            builder.Add("d", "D");
            AssertMap(builder.Build(), [.. pairs, new("d", "D")], ordering, KeyPolicy, ValuePolicy);
            AssertMap(snapshot, pairs, ordering, KeyPolicy, ValuePolicy);
        }
        AssertMap(source, pairs, ordering, KeyPolicy, ValuePolicy);
    }

    [Fact]
    public void External_sorted_set_policies_survive_conversions_and_builders()
    {
        var ordering = Order(true);
        string[] items = ["b", "A", "c"];
        IValueSortedSet<string> source = new ExternalSortedSet<string>(new ValueSortedSet<string>(items, ordering, KeyPolicy));
        AssertSet(source.ToValueSortedSet(), items, ordering, KeyPolicy);
        AssertSet(source.ToValueSortedSet(KeyPolicy), items, KeyPolicy, KeyPolicy);
        var selected = source.ToBuilder();
        Assert.Equal(ValueSetStorage.Sorted, selected.Storage);
        foreach (var builder in new[] { selected, new ValueSetBuilder<string>(source, ValueSetStorage.Sorted) })
        {
            var snapshot = builder.Build();
            AssertSet(snapshot, items, ordering, KeyPolicy);
            builder.Add("d");
            AssertSet(builder.Build(), [.. items, "d"], ordering, KeyPolicy);
            AssertSet(snapshot, items, ordering, KeyPolicy);
        }
        AssertSet(source, items, ordering, KeyPolicy);
    }

    private static IComparer<string> Order(bool descending)
        => descending ? Comparer<string>.Create((left, right) => KeyPolicy.Compare(right, left)) : KeyPolicy;

    private static void AssertMap(object value, IEnumerable<KeyValuePair<string, string>> expected,
        IComparer<string> ordering, IEqualityComparer<string> keyComparer, IEqualityComparer<string> valueComparer)
    {
        var sorted = Assert.IsAssignableFrom<IValueSortedDictionary<string, string>>(value);
        var pairs = expected.OrderBy(pair => pair.Key, ordering).ToArray();
        Assert.Same(ordering, sorted.OrderingComparer);
        Assert.Same(keyComparer, sorted.KeyComparer);
        Assert.Same(valueComparer, sorted.ValueComparer);
        Assert.Equal(pairs.Length, sorted.Count);
        Assert.Equal(pairs, sorted.ToArray());
        Assert.Equal(pairs.Select(pair => pair.Key), sorted.Keys);
        Assert.Equal(pairs.Select(pair => pair.Value), sorted.Values);
        foreach (var pair in pairs)
        {
            Assert.True(sorted.ContainsKey(pair.Key.ToUpperInvariant()));
            Assert.True(sorted.TryGetValue(pair.Key.ToUpperInvariant(), out var actual));
            Assert.Equal(pair.Value, actual);
        }
    }

    private static void AssertSet(object value, IEnumerable<string> expected,
        IComparer<string> ordering, IEqualityComparer<string> equality)
    {
        var sorted = Assert.IsAssignableFrom<IValueSortedSet<string>>(value);
        var items = expected.OrderBy(item => item, ordering).ToArray();
        Assert.Same(ordering, sorted.OrderingComparer);
        Assert.Same(equality, sorted.ElementComparer);
        Assert.Equal(items.Length, sorted.Count);
        Assert.Equal(items, sorted.ToArray());
        foreach (var item in items) Assert.True(sorted.Contains(item.ToUpperInvariant()));
    }

    private sealed class ExternalSortedMap<TKey, TValue>(IValueSortedDictionary<TKey, TValue> inner)
        : IValueSortedDictionary<TKey, TValue> where TKey : notnull
    {
        public IComparer<TKey> OrderingComparer => inner.OrderingComparer;
        public IEqualityComparer<TKey> KeyComparer => inner.KeyComparer;
        public IEqualityComparer<TValue> ValueComparer => inner.ValueComparer;
        public int Count => inner.Count;
        public IEnumerable<TKey> Keys => inner.Keys;
        public IEnumerable<TValue> Values => inner.Values;
        public TValue this[TKey key] => inner[key];
        public bool ContainsKey(TKey key) => inner.ContainsKey(key);
        public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value) => inner.TryGetValue(key, out value);
#if NETFRAMEWORK
        bool IReadOnlyDictionary<TKey, TValue>.TryGetValue(TKey key, out TValue value) => TryGetValue(key, out value!);
#endif
        public bool Contains(KeyValuePair<TKey, TValue> pair) => inner.Contains(pair);
        public bool TryGetKey(TKey equalKey, out TKey actualKey) => inner.TryGetKey(equalKey, out actualKey);
        public IValueSortedDictionary<TKey, TValue> Add(TKey key, TValue value) => Wrap(inner.Add(key, value));
        public IValueSortedDictionary<TKey, TValue> AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => Wrap(inner.AddRange(pairs));
        public IValueSortedDictionary<TKey, TValue> SetItem(TKey key, TValue value) => Wrap(inner.SetItem(key, value));
        public IValueSortedDictionary<TKey, TValue> SetItems(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => Wrap(inner.SetItems(pairs));
        public IValueSortedDictionary<TKey, TValue> Remove(TKey key) => Wrap(inner.Remove(key));
        public IValueSortedDictionary<TKey, TValue> RemoveRange(IEnumerable<TKey> keys) => Wrap(inner.RemoveRange(keys));
        public IValueSortedDictionary<TKey, TValue> Clear() => Wrap(inner.Clear());
        private static IValueSortedDictionary<TKey, TValue> Wrap(IValueSortedDictionary<TKey, TValue> value)
            => new ExternalSortedMap<TKey, TValue>(value);
        IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
        IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => AddRange(pairs);
        IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
        IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => SetItems(pairs);
        IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);
        IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys) => RemoveRange(keys);
        IValueDictionary<TKey, TValue> IValueDictionary<TKey, TValue>.Clear() => Clear();
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Add(TKey key, TValue value) => Add(key, value);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.AddRange(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => AddRange(pairs);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItem(TKey key, TValue value) => SetItem(key, value);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.SetItems(IEnumerable<KeyValuePair<TKey, TValue>> pairs) => SetItems(pairs);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Remove(TKey key) => Remove(key);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.RemoveRange(IEnumerable<TKey> keys) => RemoveRange(keys);
        IImmutableDictionary<TKey, TValue> IImmutableDictionary<TKey, TValue>.Clear() => Clear();
        public bool Equals(IValueDictionary<TKey, TValue>? other) => ValueEquality.DictionaryEquals(this, other);
        public override bool Equals(object? obj) => obj is IValueDictionary<TKey, TValue> other && Equals(other);
        public override int GetHashCode() => ValueEquality.DictionaryHash(this);
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ExternalSortedSet<T>(IValueSortedSet<T> inner) : IValueSortedSet<T>
    {
        public IComparer<T> OrderingComparer => inner.OrderingComparer;
        public IEqualityComparer<T> ElementComparer => inner.ElementComparer;
        public int Count => inner.Count;
        public bool Contains(T item) => inner.Contains(item);
        public bool TryGetValue(T equalValue, out T actualValue) => inner.TryGetValue(equalValue, out actualValue);
        public bool IsSubsetOf(IEnumerable<T> other) => inner.IsSubsetOf(other);
        public bool IsSupersetOf(IEnumerable<T> other) => inner.IsSupersetOf(other);
        public bool IsProperSubsetOf(IEnumerable<T> other) => inner.IsProperSubsetOf(other);
        public bool IsProperSupersetOf(IEnumerable<T> other) => inner.IsProperSupersetOf(other);
        public bool Overlaps(IEnumerable<T> other) => inner.Overlaps(other);
        public bool SetEquals(IEnumerable<T> other) => inner.SetEquals(other);
        public IValueSortedSet<T> Add(T item) => Wrap(inner.Add(item));
        public IValueSortedSet<T> Remove(T item) => Wrap(inner.Remove(item));
        public IValueSortedSet<T> Union(IEnumerable<T> items) => Wrap(inner.Union(items));
        public IValueSortedSet<T> Intersect(IEnumerable<T> items) => Wrap(inner.Intersect(items));
        public IValueSortedSet<T> Except(IEnumerable<T> items) => Wrap(inner.Except(items));
        public IValueSortedSet<T> SymmetricExcept(IEnumerable<T> items) => Wrap(inner.SymmetricExcept(items));
        public IValueSortedSet<T> Clear() => Wrap(inner.Clear());
        private static IValueSortedSet<T> Wrap(IValueSortedSet<T> value) => new ExternalSortedSet<T>(value);
        IValueSet<T> IValueSet<T>.Add(T item) => Add(item);
        IValueSet<T> IValueSet<T>.Remove(T item) => Remove(item);
        IValueSet<T> IValueSet<T>.Union(IEnumerable<T> items) => Union(items);
        IValueSet<T> IValueSet<T>.Intersect(IEnumerable<T> items) => Intersect(items);
        IValueSet<T> IValueSet<T>.Except(IEnumerable<T> items) => Except(items);
        IValueSet<T> IValueSet<T>.SymmetricExcept(IEnumerable<T> items) => SymmetricExcept(items);
        IValueSet<T> IValueSet<T>.Clear() => Clear();
        IImmutableSet<T> IImmutableSet<T>.Add(T item) => Add(item);
        IImmutableSet<T> IImmutableSet<T>.Remove(T item) => Remove(item);
        IImmutableSet<T> IImmutableSet<T>.Union(IEnumerable<T> items) => Union(items);
        IImmutableSet<T> IImmutableSet<T>.Intersect(IEnumerable<T> items) => Intersect(items);
        IImmutableSet<T> IImmutableSet<T>.Except(IEnumerable<T> items) => Except(items);
        IImmutableSet<T> IImmutableSet<T>.SymmetricExcept(IEnumerable<T> items) => SymmetricExcept(items);
        IImmutableSet<T> IImmutableSet<T>.Clear() => Clear();
        public bool Equals(IValueSet<T>? other) => ValueEquality.SetEquals(this, other);
        public override bool Equals(object? obj) => obj is IValueSet<T> other && Equals(other);
        public override int GetHashCode() => ValueEquality.SetHash(this);
        public IEnumerator<T> GetEnumerator() => inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
