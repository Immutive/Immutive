using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class StandardInterfaceTests
{
    private static readonly StringComparer Policy = StringComparer.OrdinalIgnoreCase;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void List_standard_updates_preserve_storage_comparer_and_prior_snapshot(int storage)
    {
        IValueList<string> value = List(storage, ["A", "b", "a", "A"]);
        IImmutableList<string> standard = value;
        Assert.Same(value, standard);
        IImmutableList<string>[] updates =
        [
            standard.Add("c"), standard.AddRange(["c", "d"]), standard.Insert(1, "c"),
            standard.InsertRange(2, ["c", "d"]), standard.Remove("a", null),
            standard.RemoveAll(x => x == "A"), standard.RemoveRange(["a", "A"], null),
            standard.RemoveRange(1, 2), standard.RemoveAt(1), standard.SetItem(0, "X"),
            standard.Replace("a", "X", null), standard.Clear()
        ];
        foreach (var updated in updates)
        {
            Assert.Equal(value.GetType(), updated.GetType());
            Assert.Same(Policy, Assert.IsAssignableFrom<IValueList<string>>(updated).ElementComparer);
        }
        Assert.Equal(new[] { "A", "b", "a", "A" }, value);
        Assert.Equal(new[] { "A", "b", "A" }, standard.Remove("a", null));
        Assert.Equal(new[] { "b", "a", "A" }, standard.Remove("a", Policy));
        Assert.Equal(new[] { "A", "b", "A" }, standard.RemoveRange(["a", "a"], null));
        Assert.Equal(new[] { "b", "A" }, standard.RemoveRange(["a", "a"], Policy));
        Assert.Equal(new[] { "A", "b", "X", "A" }, standard.Replace("a", "X", null));
        Assert.Equal(new[] { "X", "b", "a", "A" }, standard.Replace("a", "X", Policy));
        Assert.Equal(new[] { "b", "a" }, standard.RemoveAll(x => x == "A"));
        Assert.Equal(new[] { "A", "c", "d", "b", "a", "A" }, standard.InsertRange(1, ["c", "d"]));
        Assert.Same(value, standard.Remove("missing", null));
        Assert.Same(value, standard.RemoveRange(["missing"], null));
        Assert.Same(value, standard.RemoveAll(_ => false));
        Assert.Throws<ArgumentException>(() => standard.Replace("missing", "X", null));

        IValueList<string> narrowed = value.AddRange(["c"]).InsertRange(0, ["start"])
            .RemoveRange(0, 1).Remove("c", null).RemoveAll(_ => false)
            .RemoveRange(Array.Empty<string>(), null).Replace("A", "Z", null);
        Assert.Equal(new[] { "Z", "b", "a", "A" }, narrowed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void List_search_ranges_match_standard_results_and_use_the_operation_comparer(int storage)
    {
        string[] data = ["A", "b", "a", "b", "A"];
        IImmutableList<string> reference = data.ToImmutableList();
        IImmutableList<string> actual = List(storage, data);
        foreach (var comparer in new IEqualityComparer<string>?[] { null, Policy })
        foreach (var item in new[] { "A", "a", "b", "missing" })
        {
            for (int index = 0; index <= data.Length; index++)
            for (int count = 0; count <= data.Length - index; count++)
                Assert.Equal(reference.IndexOf(item, index, count, comparer), actual.IndexOf(item, index, count, comparer));
            for (int index = 0; index < data.Length; index++)
            for (int count = 0; count <= index + 1; count++)
                Assert.Equal(reference.LastIndexOf(item, index, count, comparer), actual.LastIndexOf(item, index, count, comparer));
        }
        Assert.Equal(2, actual.IndexOf("a", 0, actual.Count, null));
        Assert.Equal(0, actual.IndexOf("a", 0, actual.Count, Policy));
        Assert.Equal(2, actual.LastIndexOf("a", actual.Count - 1, actual.Count, null));
        Assert.Equal(4, actual.LastIndexOf("a", actual.Count - 1, actual.Count, Policy));
        IImmutableList<string> empty = actual.Clear();
        Assert.Equal(-1, empty.IndexOf("a", 0, 0, null));
        Assert.Equal(-1, empty.LastIndexOf("a", 0, 0, null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void List_invalid_arguments_fail_without_changing_the_original(int storage)
    {
        IImmutableList<string> list = List(storage, ["a", "b"]);
        Assert.Throws<ArgumentNullException>(() => list.AddRange(null!));
        Assert.Throws<ArgumentNullException>(() => list.InsertRange(0, null!));
        Assert.Throws<ArgumentNullException>(() => list.RemoveRange(null!, null));
        Assert.Throws<ArgumentNullException>(() => list.RemoveAll(null!));
        var negativeIndex = Assert.Throws<ArgumentOutOfRangeException>("index", () => list.IndexOf("a", -1, 0, null));
        Assert.Equal(-1, negativeIndex.ActualValue);
        int invalidIndex = list.Count + 1;
        var pastEnd = Assert.Throws<ArgumentOutOfRangeException>("index", () => list.IndexOf("a", invalidIndex, 0, null));
        Assert.Equal(invalidIndex, pastEnd.ActualValue);
        Assert.Throws<ArgumentOutOfRangeException>(() => list.IndexOf("a", 1, -1, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.IndexOf("a", 1, int.MaxValue, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.LastIndexOf("a", -1, 0, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.LastIndexOf("a", 2, 1, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.LastIndexOf("a", 1, -1, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.LastIndexOf("a", 0, 2, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.LastIndexOf("a", 1, int.MaxValue, null));
        var negativeInsertion = Assert.Throws<ArgumentOutOfRangeException>("index", () => list.InsertRange(-1, []));
        Assert.Equal(-1, negativeInsertion.ActualValue);
        Assert.Throws<ArgumentOutOfRangeException>(() => list.InsertRange(3, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.RemoveRange(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => list.RemoveRange(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => list.RemoveRange(1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.Clear().LastIndexOf("a", 1, 0, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => list.Clear().LastIndexOf("a", 0, 1, null));
        Assert.Equal(new[] { "a", "b" }, list);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Set_standard_operations_and_readonly_diamond_preserve_the_value_contract(int storage)
    {
        string stored = new('A', 1);
        string lookup = new('a', 1);
        string missing = new('z', 1);
        IValueSet<string> value = Set(storage, [stored, "b"]);
        IImmutableSet<string> standard = value;
        Assert.Same(value, standard);
        Assert.True(standard.TryGetValue(lookup, out var canonical));
        Assert.Same(stored, canonical);
        Assert.False(standard.TryGetValue(missing, out var absent));
        Assert.Same(missing, absent);
        Assert.True(value.Contains("a"));
        Assert.True(standard.Contains("a"));
        Assert.True(value.IsSubsetOf(["A", "B", "c"]));
        Assert.True(standard.IsSubsetOf(["A", "B", "c"]));
        Assert.True(value.IsSupersetOf(["A"]));
        Assert.True(standard.IsSupersetOf(["A"]));
        Assert.True(value.IsProperSubsetOf(["a", "b", "c"]));
        Assert.True(standard.IsProperSubsetOf(["a", "b", "c"]));
        Assert.True(value.IsProperSupersetOf(["a"]));
        Assert.True(standard.IsProperSupersetOf(["a"]));
        Assert.True(value.Overlaps(["B"]));
        Assert.True(standard.Overlaps(["B"]));
        Assert.True(value.SetEquals(["a", "B", "A"]));
        Assert.True(standard.SetEquals(["a", "B", "A"]));
        IImmutableSet<string>[] updates =
        [standard.Add("c"), standard.Remove("a"), standard.Union(["c"]), standard.Intersect(["a"]),
            standard.Except(["a"]), standard.SymmetricExcept(["b", "c", "c"]), standard.Clear()];
        foreach (var updated in updates)
        {
            Assert.Equal(value.GetType(), updated.GetType());
            Assert.Same(Policy, Assert.IsAssignableFrom<IValueSet<string>>(updated).ElementComparer);
        }
        Assert.True(standard.SymmetricExcept(["b", "c", "c"]).SetEquals(["a", "c"]));
        Assert.True(value.SetEquals(["A", "b"]));
        Assert.Throws<ArgumentNullException>(() => standard.Union(null!));
        Assert.Throws<ArgumentNullException>(() => standard.Intersect(null!));
        Assert.Throws<ArgumentNullException>(() => standard.Except(null!));
        Assert.Throws<ArgumentNullException>(() => standard.SymmetricExcept(null!));
    }

    [Fact]
    public void Set_lookup_supports_null_representatives_and_echoes_missing_null()
    {
        IImmutableSet<string?> set = new ValueSet<string?>([null, "a"]);
        Assert.True(set.TryGetValue(null, out var found));
        Assert.Null(found);
        Assert.False(set.Remove(null).TryGetValue(null, out var missing));
        Assert.Null(missing);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Dictionary_standard_operations_preserve_policies_and_duplicate_rules(int storage)
    {
        string stored = new('A', 1);
        string lookup = new('a', 1);
        string missing = new('z', 1);
        IValueDictionary<string, string> value = Dictionary(storage, [new(stored, "X"), new("b", "Y")]);
        IImmutableDictionary<string, string> standard = value;
        Assert.Same(value, standard);
        Assert.True(standard.TryGetKey(lookup, out var canonical));
        Assert.Same(stored, canonical);
        Assert.False(standard.TryGetKey(missing, out var absent));
        Assert.Same(missing, absent);
        Assert.True(standard.Contains(new("a", "x")));
        Assert.False(standard.Contains(new("a", "different")));
        Assert.False(standard.Contains(new("absent", "x")));
        Assert.Equal(2, standard.Add("a", "x").Count);
        Assert.Equal(3, standard.AddRange([new("a", "x"), new("c", "Z"), new("C", "z")]).Count);
        Assert.Throws<ArgumentException>(() => standard.Add("a", "different"));
        Assert.Throws<ArgumentException>(() => standard.AddRange([new("c", "Z"), new("A", "different")]));
        Assert.Throws<ArgumentException>(() => standard.AddRange([new("c", "first"), new("C", "different")]));
        Assert.Equal("last", standard.SetItems([new("c", "first"), new("C", "last")])["c"]);
        IImmutableDictionary<string, string>[] updates =
        [standard.Add("c", "Z"), standard.AddRange([new("c", "Z")]), standard.SetItem("a", "Z"),
            standard.SetItems([new("a", "Z"), new("c", "W")]), standard.Remove("a"),
            standard.RemoveRange(["a", "missing", "a"]), standard.Clear()];
        foreach (var updated in updates)
        {
            Assert.Equal(value.GetType(), updated.GetType());
            var result = Assert.IsAssignableFrom<IValueDictionary<string, string>>(updated);
            Assert.Same(Policy, result.KeyComparer);
            Assert.Same(Policy, result.ValueComparer);
        }
        IValueDictionary<string, string> narrowed = value.AddRange([new("c", "Z")])
            .SetItems([new("c", "W")]).RemoveRange(["b"]);
        Assert.Equal("W", narrowed["c"]);
        Assert.Equal(2, narrowed.Count);
        Assert.Equal("X", value["a"]);
        Assert.Equal(2, value.Count);
        Assert.Throws<ArgumentNullException>(() => standard.TryGetKey(null!, out _));
        Assert.Throws<ArgumentNullException>(() => standard.AddRange(null!));
        Assert.Throws<ArgumentNullException>(() => standard.SetItems(null!));
        Assert.Throws<ArgumentNullException>(() => standard.RemoveRange(null!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Stack_and_queue_work_with_standard_interfaces_and_external_explicit_implementations(bool external)
    {
        IValueStack<string> stackValue = new ValueStack<string>(["A", "b"], Policy);
        IValueQueue<string> queueValue = new ValueQueue<string>(["A", "b"], Policy);
        if (external)
        {
            stackValue = new MinimalStack(stackValue);
            queueValue = new MinimalQueue(queueValue);
        }
        IImmutableStack<string> stack = stackValue;
        IImmutableQueue<string> queue = queueValue;
        Assert.Same(stackValue, stack);
        Assert.Same(queueValue, queue);
        Assert.False(stack.IsEmpty);
        Assert.False(queue.IsEmpty);
        Assert.Equal("A", stack.Peek());
        Assert.Equal("A", queue.Peek());
        Assert.Equal(new[] { "c", "A", "b" }, stack.Push("c"));
        Assert.Equal(new[] { "A", "b", "c" }, queue.Enqueue("c"));
        Assert.Equal(new[] { "b" }, stack.Pop());
        Assert.Equal(new[] { "b" }, queue.Dequeue());
        foreach (var updated in new[] { stack.Push("c"), stack.Pop(), stack.Clear() })
        {
            Assert.Equal(stackValue.GetType(), updated.GetType());
            Assert.Same(Policy, Assert.IsAssignableFrom<IValueStack<string>>(updated).ElementComparer);
        }
        foreach (var updated in new[] { queue.Enqueue("c"), queue.Dequeue(), queue.Clear() })
        {
            Assert.Equal(queueValue.GetType(), updated.GetType());
            Assert.Same(Policy, Assert.IsAssignableFrom<IValueQueue<string>>(updated).ElementComparer);
        }
        Assert.True(stack.Clear().IsEmpty);
        Assert.True(queue.Clear().IsEmpty);
        Assert.Throws<InvalidOperationException>(() => stack.Clear().Peek());
        Assert.Throws<InvalidOperationException>(() => stack.Clear().Pop());
        Assert.Throws<InvalidOperationException>(() => queue.Clear().Peek());
        Assert.Throws<InvalidOperationException>(() => queue.Clear().Dequeue());
        Assert.Equal(new[] { "A", "b" }, stackValue);
        Assert.Equal(new[] { "A", "b" }, queueValue);
    }

    private static IValueList<string> List(int storage, string[] items) => storage switch
    {
        0 => new ValueArray<string>(items, Policy),
        1 => new ValueList<string>(items, Policy),
        _ => new MinimalList(new ValueArray<string>(items, Policy))
    };

    private static IValueSet<string> Set(int storage, string[] items) => storage switch
    {
        0 => new ValueSet<string>(items, Policy),
        1 => new ValueHashSet<string>(items, Policy),
        2 => new ValueSortedSet<string>(items, Policy, Policy),
        3 => new ValueFrozenSet<string>(items, Policy),
        _ => new MinimalSet(new ValueSet<string>(items, Policy))
    };

    private static IValueDictionary<string, string> Dictionary(int storage, KeyValuePair<string, string>[] items) => storage switch
    {
        0 => new ValueDictionary<string, string>(items, Policy, Policy),
        1 => new ValueHashDictionary<string, string>(items, Policy, Policy),
        2 => new ValueSortedDictionary<string, string>(items, Policy, Policy, Policy),
        3 => new ValueSortedArrayDictionary<string, string>(items, Policy, Policy, Policy),
        4 => new ValueFrozenDictionary<string, string>(items, Policy, Policy),
        _ => new MinimalDictionary(new ValueDictionary<string, string>(items, Policy, Policy))
    };

    // External implementations provide both the value contract and explicit standard bridges.
    // The same implementations compile on modern .NET and .NET Framework without DIM support.
    private sealed class MinimalList(IValueList<string> items) : IValueList<string>
    {
        public int Count => items.Count;
        public string this[int index] => items[index];
        public IEqualityComparer<string> ElementComparer => items.ElementComparer;
        public IValueList<string> Add(string item) => new MinimalList(items.Add(item));
        public IValueList<string> Insert(int index, string item) => new MinimalList(items.Insert(index, item));
        public IValueList<string> SetItem(int index, string item) => new MinimalList(items.SetItem(index, item));
        public IValueList<string> RemoveAt(int index) => new MinimalList(items.RemoveAt(index));
        public IValueList<string> Clear() => new MinimalList(items.Clear());
        private IValueList<string> Wrap(IValueList<string> updated) => ReferenceEquals(items, updated) ? this : new MinimalList(updated);
        public IValueList<string> AddRange(IEnumerable<string> values) => Wrap(items.AddRange(values));
        public IValueList<string> InsertRange(int index, IEnumerable<string> values) => Wrap(items.InsertRange(index, values));
        public IValueList<string> Remove(string value, IEqualityComparer<string>? comparer) => Wrap(items.Remove(value, comparer));
        public IValueList<string> RemoveAll(Predicate<string> match) => Wrap(items.RemoveAll(match));
        public IValueList<string> RemoveRange(IEnumerable<string> values, IEqualityComparer<string>? comparer) => Wrap(items.RemoveRange(values, comparer));
        public IValueList<string> RemoveRange(int index, int count) => Wrap(items.RemoveRange(index, count));
        public IValueList<string> Replace(string oldValue, string newValue, IEqualityComparer<string>? comparer) => Wrap(items.Replace(oldValue, newValue, comparer));
        public int IndexOf(string value, int index, int count, IEqualityComparer<string>? comparer) => items.IndexOf(value, index, count, comparer);
        public int LastIndexOf(string value, int index, int count, IEqualityComparer<string>? comparer) => items.LastIndexOf(value, index, count, comparer);
        IImmutableList<string> IImmutableList<string>.Add(string value) => Add(value);
        IImmutableList<string> IImmutableList<string>.AddRange(IEnumerable<string> values) => AddRange(values);
        IImmutableList<string> IImmutableList<string>.Insert(int index, string value) => Insert(index, value);
        IImmutableList<string> IImmutableList<string>.InsertRange(int index, IEnumerable<string> values) => InsertRange(index, values);
        IImmutableList<string> IImmutableList<string>.Remove(string value, IEqualityComparer<string>? comparer) => Remove(value, comparer);
        IImmutableList<string> IImmutableList<string>.RemoveAll(Predicate<string> match) => RemoveAll(match);
        IImmutableList<string> IImmutableList<string>.RemoveRange(IEnumerable<string> values, IEqualityComparer<string>? comparer) => RemoveRange(values, comparer);
        IImmutableList<string> IImmutableList<string>.RemoveRange(int index, int count) => RemoveRange(index, count);
        IImmutableList<string> IImmutableList<string>.RemoveAt(int index) => RemoveAt(index);
        IImmutableList<string> IImmutableList<string>.SetItem(int index, string value) => SetItem(index, value);
        IImmutableList<string> IImmutableList<string>.Replace(string oldValue, string newValue, IEqualityComparer<string>? comparer) => Replace(oldValue, newValue, comparer);
        IImmutableList<string> IImmutableList<string>.Clear() => Clear();
        public bool Equals(IValueList<string>? other) => ValueEquality.OrderedEquals(this, other);
        public override bool Equals(object? other) => other is IValueList<string> list && Equals(list);
        public override int GetHashCode() => ValueEquality.OrderedHash(this);
        public IEnumerator<string> GetEnumerator() => items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class MinimalSet(IValueSet<string> items) : IValueSet<string>
    {
        public int Count => items.Count;
        public IEqualityComparer<string> ElementComparer => items.ElementComparer;
        public bool Contains(string item) => items.Contains(item);
        public bool IsSubsetOf(IEnumerable<string> other) => items.IsSubsetOf(other);
        public bool IsSupersetOf(IEnumerable<string> other) => items.IsSupersetOf(other);
        public bool IsProperSubsetOf(IEnumerable<string> other) => items.IsProperSubsetOf(other);
        public bool IsProperSupersetOf(IEnumerable<string> other) => items.IsProperSupersetOf(other);
        public bool Overlaps(IEnumerable<string> other) => items.Overlaps(other);
        public bool SetEquals(IEnumerable<string> other) => items.SetEquals(other);
        public bool TryGetValue(string equalValue, out string actualValue) => items.TryGetValue(equalValue, out actualValue);
        public IValueSet<string> Add(string item) => new MinimalSet(items.Add(item));
        public IValueSet<string> Remove(string item) => new MinimalSet(items.Remove(item));
        public IValueSet<string> Union(IEnumerable<string> other) => new MinimalSet(items.Union(other));
        public IValueSet<string> Intersect(IEnumerable<string> other) => new MinimalSet(items.Intersect(other));
        public IValueSet<string> Except(IEnumerable<string> other) => new MinimalSet(items.Except(other));
        public IValueSet<string> SymmetricExcept(IEnumerable<string> other) => new MinimalSet(items.SymmetricExcept(other));
        public IValueSet<string> Clear() => new MinimalSet(items.Clear());
        IImmutableSet<string> IImmutableSet<string>.Add(string value) => Add(value);
        IImmutableSet<string> IImmutableSet<string>.Remove(string value) => Remove(value);
        IImmutableSet<string> IImmutableSet<string>.Union(IEnumerable<string> other) => Union(other);
        IImmutableSet<string> IImmutableSet<string>.Intersect(IEnumerable<string> other) => Intersect(other);
        IImmutableSet<string> IImmutableSet<string>.Except(IEnumerable<string> other) => Except(other);
        IImmutableSet<string> IImmutableSet<string>.SymmetricExcept(IEnumerable<string> other) => SymmetricExcept(other);
        IImmutableSet<string> IImmutableSet<string>.Clear() => Clear();
        public bool Equals(IValueSet<string>? other) => ValueEquality.SetEquals(this, other);
        public override bool Equals(object? other) => other is IValueSet<string> set && Equals(set);
        public override int GetHashCode() => ValueEquality.SetHash(this);
        public IEnumerator<string> GetEnumerator() => items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class MinimalDictionary(IValueDictionary<string, string> items) : IValueDictionary<string, string>
    {
        public int Count => items.Count;
        public string this[string key] => items[key];
        public IEnumerable<string> Keys => items.Keys;
        public IEnumerable<string> Values => items.Values;
        public IEqualityComparer<string> KeyComparer => items.KeyComparer;
        public IEqualityComparer<string> ValueComparer => items.ValueComparer;
        public bool ContainsKey(string key) => items.ContainsKey(key);
        public bool TryGetValue(string key, [MaybeNullWhen(false)] out string value) => items.TryGetValue(key, out value);
#if NETFRAMEWORK
        bool IReadOnlyDictionary<string, string>.TryGetValue(string key, out string value) => TryGetValue(key, out value!);
#endif
        public IValueDictionary<string, string> Add(string key, string value) => new MinimalDictionary(items.Add(key, value));
        public IValueDictionary<string, string> SetItem(string key, string value) => new MinimalDictionary(items.SetItem(key, value));
        public IValueDictionary<string, string> Remove(string key) => new MinimalDictionary(items.Remove(key));
        public IValueDictionary<string, string> Clear() => new MinimalDictionary(items.Clear());
        public IValueDictionary<string, string> AddRange(IEnumerable<KeyValuePair<string, string>> pairs) => new MinimalDictionary(items.AddRange(pairs));
        public IValueDictionary<string, string> SetItems(IEnumerable<KeyValuePair<string, string>> pairs) => new MinimalDictionary(items.SetItems(pairs));
        public IValueDictionary<string, string> RemoveRange(IEnumerable<string> keys) => new MinimalDictionary(items.RemoveRange(keys));
        public bool Contains(KeyValuePair<string, string> pair) => items.Contains(pair);
        public bool TryGetKey(string equalKey, out string actualKey) => items.TryGetKey(equalKey, out actualKey);
        IImmutableDictionary<string, string> IImmutableDictionary<string, string>.Add(string key, string value) => Add(key, value);
        IImmutableDictionary<string, string> IImmutableDictionary<string, string>.AddRange(IEnumerable<KeyValuePair<string, string>> pairs) => AddRange(pairs);
        IImmutableDictionary<string, string> IImmutableDictionary<string, string>.SetItem(string key, string value) => SetItem(key, value);
        IImmutableDictionary<string, string> IImmutableDictionary<string, string>.SetItems(IEnumerable<KeyValuePair<string, string>> pairs) => SetItems(pairs);
        IImmutableDictionary<string, string> IImmutableDictionary<string, string>.Remove(string key) => Remove(key);
        IImmutableDictionary<string, string> IImmutableDictionary<string, string>.RemoveRange(IEnumerable<string> keys) => RemoveRange(keys);
        IImmutableDictionary<string, string> IImmutableDictionary<string, string>.Clear() => Clear();
        public bool Equals(IValueDictionary<string, string>? other) => ValueEquality.DictionaryEquals(this, other);
        public override bool Equals(object? other) => other is IValueDictionary<string, string> map && Equals(map);
        public override int GetHashCode() => ValueEquality.DictionaryHash(this);
        public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class MinimalStack(IValueStack<string> items) : IValueStack<string>
    {
        public int Count => items.Count;
        public IEqualityComparer<string> ElementComparer => items.ElementComparer;
        bool IValueStack<string>.IsEmpty => items.IsEmpty;
        string IValueStack<string>.Peek() => items.Peek();
        IValueStack<string> IValueStack<string>.Push(string item) => new MinimalStack(items.Push(item));
        IValueStack<string> IValueStack<string>.Pop() => new MinimalStack(items.Pop());
        IValueStack<string> IValueStack<string>.Clear() => new MinimalStack(items.Clear());
        bool IImmutableStack<string>.IsEmpty => items.IsEmpty;
        string IImmutableStack<string>.Peek() => items.Peek();
        IImmutableStack<string> IImmutableStack<string>.Push(string value) => ((IValueStack<string>)this).Push(value);
        IImmutableStack<string> IImmutableStack<string>.Pop() => ((IValueStack<string>)this).Pop();
        IImmutableStack<string> IImmutableStack<string>.Clear() => ((IValueStack<string>)this).Clear();
        public bool Equals(IValueStack<string>? other) => ValueEquality.OrderedEquals(this, other);
        public override bool Equals(object? other) => other is IValueStack<string> stack && Equals(stack);
        public override int GetHashCode() => ValueEquality.OrderedHash(this);
        public IEnumerator<string> GetEnumerator() => items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class MinimalQueue(IValueQueue<string> items) : IValueQueue<string>
    {
        public int Count => items.Count;
        public IEqualityComparer<string> ElementComparer => items.ElementComparer;
        bool IValueQueue<string>.IsEmpty => items.IsEmpty;
        string IValueQueue<string>.Peek() => items.Peek();
        IValueQueue<string> IValueQueue<string>.Enqueue(string item) => new MinimalQueue(items.Enqueue(item));
        IValueQueue<string> IValueQueue<string>.Dequeue() => new MinimalQueue(items.Dequeue());
        IValueQueue<string> IValueQueue<string>.Clear() => new MinimalQueue(items.Clear());
        bool IImmutableQueue<string>.IsEmpty => items.IsEmpty;
        string IImmutableQueue<string>.Peek() => items.Peek();
        IImmutableQueue<string> IImmutableQueue<string>.Enqueue(string value) => ((IValueQueue<string>)this).Enqueue(value);
        IImmutableQueue<string> IImmutableQueue<string>.Dequeue() => ((IValueQueue<string>)this).Dequeue();
        IImmutableQueue<string> IImmutableQueue<string>.Clear() => ((IValueQueue<string>)this).Clear();
        public bool Equals(IValueQueue<string>? other) => ValueEquality.OrderedEquals(this, other);
        public override bool Equals(object? other) => other is IValueQueue<string> queue && Equals(queue);
        public override int GetHashCode() => ValueEquality.OrderedHash(this);
        public IEnumerator<string> GetEnumerator() => items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
