using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class OrderedDictionaryStandardContractTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Standard_dictionary_operations_preserve_order_policies_and_ordered_equality(bool external)
    {
        string storedKey = new('B', 1);
        var concrete = new ValueOrderedDictionary<string, string>(
            [new(storedKey, "X"), new("a", "Y")], StringComparer.OrdinalIgnoreCase, StringComparer.Ordinal);
        IValueOrderedDictionary<string, string> source = external ? new ExternalOrderedMap(concrete) : concrete;
        IImmutableDictionary<string, string> standard = source;

        Assert.Same(source, standard);
        Assert.False(standard is IValueDictionary<string, string>);
        Assert.True(standard.Contains(new("b", "X")));
        Assert.False(standard.Contains(new("B", "x")));
        Assert.False(standard.Contains(new("missing", "X")));
        Assert.True(standard.TryGetKey(new string('b', 1), out var representative));
        Assert.Same(storedKey, representative);
        string missingKey = new('z', 1);
        Assert.False(standard.TryGetKey(missingKey, out var missingRepresentative));
        Assert.Same(missingKey, missingRepresentative);

        var added = standard.AddRange([new("b", "X"), new("C", "Z"), new("c", "Z"), new("D", "W")]);
        Assert.Equal(new[] { "B", "a", "C", "D" }, added.Keys);
        Assert.Equal(new[] { "X", "Y", "Z", "W" }, added.Values);
        Assert.True(added.TryGetKey("b", out var retainedKey));
        Assert.Same(storedKey, retainedKey);
        Assert.Throws<ArgumentException>(() => standard.Add("b", "x"));
        Assert.Throws<ArgumentException>(() => standard.AddRange([new("C", "Z"), new("b", "x")]));
        Assert.Throws<ArgumentException>(() => standard.AddRange([new("C", "Z"), new("c", "different")]));

        var changed = standard.SetItems([new("b", "changed"), new("C", "first"), new("c", "last"), new("d", "new")]);
        Assert.Equal(new[] { "B", "a", "C", "d" }, changed.Keys);
        Assert.Equal(new[] { "changed", "Y", "last", "new" }, changed.Values);
        Assert.True(changed.TryGetKey("b", out var changedRepresentative));
        Assert.Same(storedKey, changedRepresentative);
        Assert.Equal(new[] { "a", "D" }, added.RemoveRange(["c", "missing", "B", "b"]).Keys);

        IImmutableDictionary<string, string>[] updates =
        [
            standard.Add("C", "Z"), added, standard.SetItem("b", "new"), changed,
            standard.Remove("b"), standard.RemoveRange(["a"]), standard.Clear()
        ];
        foreach (var update in updates)
        {
            var ordered = Assert.IsAssignableFrom<IValueOrderedDictionary<string, string>>(update);
            Assert.Equal(source.GetType(), ordered.GetType());
            Assert.Same(source.KeyComparer, ordered.KeyComparer);
            Assert.Same(source.ValueComparer, ordered.ValueComparer);
        }

        IValueOrderedDictionary<string, string> narrowed = source.AddRange([new("C", "Z")])
            .SetItems([new("b", "new")]).RemoveRange(["a"]);
        Assert.Equal(new[] { "B", "C" }, narrowed.Keys);
        Assert.Equal(new KeyValuePair<string, string>("B", "new"), narrowed.GetAt(0));
        Assert.Equal(new[] { "B", "a" }, source.Keys);
        Assert.Equal(new[] { "X", "Y" }, source.Values);
        Assert.True(source.Equals(concrete));
        Assert.True(concrete.Equals(source));
        Assert.Equal(concrete.GetHashCode(), source.GetHashCode());
        Assert.False(object.Equals(source, source.ToValueDictionary()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Standard_ordered_bulk_operations_validate_inputs_without_modifying_the_snapshot(bool external)
    {
        IValueOrderedDictionary<string, string> source = new ValueOrderedDictionary<string, string>([new("key", "value")]);
        if (external) source = new ExternalOrderedMap(source);
        IImmutableDictionary<string, string> standard = source;

        Assert.Throws<ArgumentNullException>(() => standard.AddRange(null!));
        Assert.Throws<ArgumentNullException>(() => standard.SetItems(null!));
        Assert.Throws<ArgumentNullException>(() => standard.RemoveRange(null!));
        Assert.Throws<ArgumentNullException>(() => standard.TryGetKey(null!, out _));
        Assert.Throws<ArgumentNullException>(() => standard.Contains(new(null!, "value")));
        Assert.Throws<ArgumentNullException>(() => standard.AddRange([new(null!, "value")]));
        Assert.Throws<ArgumentNullException>(() => standard.SetItems([new(null!, "value")]));
        Assert.Throws<ArgumentNullException>(() => standard.RemoveRange([null!]));
        Assert.Equal(source, standard.AddRange([]));
        Assert.Equal(source, standard.SetItems([]));
        Assert.Equal(source, standard.RemoveRange([]));

        Assert.Throws<InvalidOperationException>(() => standard.AddRange(ThrowingPairs()));
        Assert.Throws<InvalidOperationException>(() => standard.SetItems(ThrowingPairs()));
        Assert.Throws<InvalidOperationException>(() => standard.RemoveRange(ThrowingKeys()));
        Assert.Equal(new[] { new KeyValuePair<string, string>("key", "value") }, source.ToArray());

        static IEnumerable<KeyValuePair<string, string>> ThrowingPairs()
        {
            yield return new("added", "new");
            throw new InvalidOperationException("Input enumeration failed.");
        }
        static IEnumerable<string> ThrowingKeys()
        {
            yield return "key";
            throw new InvalidOperationException("Input enumeration failed.");
        }
    }

    [Fact]
    public void Concrete_ordered_bulk_operations_retain_equal_value_representatives_and_existing_positions()
    {
        string storedValue = new('X', 1);
        var source = new ValueOrderedDictionary<string, string>(
            [new("a", storedValue), new("b", "Y")], StringComparer.Ordinal, StringComparer.OrdinalIgnoreCase);

        ValueOrderedDictionary<string, string> added = source.AddRange([new("a", "x"), new("A", "Z")]);
        ValueOrderedDictionary<string, string> changed = source.SetItems([new("a", "x"), new("A", "first"), new("A", "last")]);
        ValueOrderedDictionary<string, string> removed = changed.RemoveRange(["missing", "b"]);

        Assert.Equal(new[] { "a", "b", "A" }, added.Keys);
        Assert.Equal(new[] { "a", "b", "A" }, changed.Keys);
        Assert.Same(storedValue, added["a"]);
        Assert.Same(storedValue, changed["a"]);
        Assert.Equal("last", changed["A"]);
        Assert.Equal(new[] { "a", "A" }, removed.Keys);
        Assert.Equal(new[] { "a", "b" }, source.Keys);
        Assert.Same(StringComparer.Ordinal, removed.KeyComparer);
        Assert.Same(StringComparer.OrdinalIgnoreCase, removed.ValueComparer);
    }

    private sealed class ExternalOrderedMap(IValueOrderedDictionary<string, string> inner)
        : IValueOrderedDictionary<string, string>
    {
        public IEqualityComparer<string> KeyComparer => inner.KeyComparer;
        public IEqualityComparer<string> ValueComparer => inner.ValueComparer;
        public int Count => inner.Count;
        public IEnumerable<string> Keys => inner.Keys;
        public IEnumerable<string> Values => inner.Values;
        public string this[string key] => inner[key];
        public KeyValuePair<string, string> GetAt(int index) => inner.GetAt(index);
        public bool ContainsKey(string key) => inner.ContainsKey(key);
        public bool TryGetValue(string key, [MaybeNullWhen(false)] out string value) => inner.TryGetValue(key, out value);
        public IValueOrderedDictionary<string, string> Add(string key, string value) => new ExternalOrderedMap(inner.Add(key, value));
        public IValueOrderedDictionary<string, string> Insert(int index, string key, string value) => new ExternalOrderedMap(inner.Insert(index, key, value));
        public IValueOrderedDictionary<string, string> SetItem(string key, string value) => new ExternalOrderedMap(inner.SetItem(key, value));
        public IValueOrderedDictionary<string, string> Remove(string key) => new ExternalOrderedMap(inner.Remove(key));
        public IValueOrderedDictionary<string, string> RemoveAt(int index) => new ExternalOrderedMap(inner.RemoveAt(index));
        public IValueOrderedDictionary<string, string> Clear() => new ExternalOrderedMap(inner.Clear());
        public bool Equals(IValueOrderedDictionary<string, string>? other) => ValueEquality.OrderedDictionaryEquals(this, other);
        public override bool Equals(object? other) => other is IValueOrderedDictionary<string, string> map && Equals(map);
        public override int GetHashCode() => ValueEquality.OrderedDictionaryHash(this);
        public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => inner.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
