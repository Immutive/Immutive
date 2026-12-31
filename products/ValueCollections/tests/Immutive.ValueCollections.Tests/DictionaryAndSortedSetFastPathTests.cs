using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class DictionaryAndSortedSetFastPathTests
{
    [Theory]
    [InlineData(ValueDictionaryStorage.Sorted)]
    [InlineData(ValueDictionaryStorage.SortedArray)]
    [InlineData(ValueDictionaryStorage.Hash)]
    [InlineData(ValueDictionaryStorage.PersistentHash)]
    [InlineData(ValueDictionaryStorage.Frozen)]
    public void Lookups_distinguish_gaps_from_present_null_values(ValueDictionaryStorage storage)
    {
        var builder = new ValueDictionaryBuilder<int, string?>(storage);
        CheckMissing(builder, 0);
        builder.Add(int.MaxValue, "last");
        builder.Add(int.MinValue, "first");
        builder.Add(0, null);
        var before = builder.Build();
        Assert.Throws<ArgumentException>(() => builder.Add(0, "conflict"));
        CheckContents(builder);
        Assert.True(builder.Remove(0));
        CheckMissing(builder, 0);
        Assert.True(builder.TryAdd(0, "replacement"));
        Assert.Equal("replacement", builder.Build()[0]);
        CheckContents(before);

        static void CheckContents(IReadOnlyDictionary<int, string?> map)
        {
            Assert.Equal("first", map[int.MinValue]);
            Assert.Equal("last", map[int.MaxValue]);
            Assert.True(map.TryGetValue(0, out var value));
            Assert.Null(value);
            CheckMissing(map, -1);
            CheckMissing(map, 1);
        }

        static void CheckMissing(IReadOnlyDictionary<int, string?> map, int key)
        {
            Assert.False(map.TryGetValue(key, out var value));
            Assert.Null(value);
            Assert.Throws<KeyNotFoundException>(() => map[key]);
        }
    }

    [Fact]
    public void Null_inputs_keep_the_original_lookup_and_validation_behavior()
    {
        var set = new ValueSortedSet<string?>(["a", null, null]).ToBuilder();
        Assert.False(set.Add(null));
        Assert.Equal(new string?[] { null, "a" }, set.Build().ToArray());

        // Bypassing TryGetKey would change the parameter named by the exception.
        Assert.Throws<ArgumentNullException>("equalKey", () => new ValueSortedDictionary<string, int>([new(null!, 1)]));
        var map = ValueSortedDictionary<string, int>.Empty.Add("a", 1);
        Assert.Throws<ArgumentNullException>("equalKey", () => map.TryGetValue(null!, out _));
        Assert.Throws<ArgumentNullException>("equalKey", () => map.SetItem(null!, 2));
        foreach (var storage in new[] { ValueDictionaryStorage.Sorted, ValueDictionaryStorage.SortedArray })
        {
            var builder = new ValueDictionaryBuilder<string, int>(map, storage);
            Assert.Throws<ArgumentNullException>("equalKey", () => builder.TryGetValue(null!, out _));
            Assert.Throws<ArgumentNullException>("equalKey", () => builder.TryAdd(null!, 2));
            Assert.Throws<ArgumentNullException>("equalKey", () => builder[null!] = 2);
            Assert.Equal(new KeyValuePair<string, int>("a", 1), Assert.Single(builder.Build()));
        }
    }

    [Fact]
    public void Matching_order_alone_cannot_identify_a_key_or_element()
    {
        // Only one policy differs from the library defaults in each string case.
        CheckCollision("A", "a", StringComparer.OrdinalIgnoreCase, EqualityComparer<string>.Default);
        CheckCollision(new string('x', 1), new string('x', 1), StringComparer.Ordinal, new ReferenceKeys());
        CheckCollision(new ExternalKey(1, 1), new ExternalKey(1, 2),
            Comparer<ExternalKey>.Default, EqualityComparer<ExternalKey>.Default);
    }

    private static void CheckCollision<T>(T stored, T probe, IComparer<T> order, IEqualityComparer<T> equality)
        where T : class
    {
        Assert.Throws<ArgumentException>(() => new ValueSortedSet<T>([stored, probe], order, equality));
        var set = new ValueSortedSet<T>([stored], order, equality).ToBuilder();
        var previous = set.Build();
        Assert.Throws<ArgumentException>(() => set.Add(probe));
        Assert.Same(stored, Assert.Single(set));
        Assert.True(set.Remove(stored));
        Assert.True(set.Add(probe));
        Assert.Same(probe, Assert.Single(set.Build()));
        Assert.Same(stored, Assert.Single(previous));

        Assert.Throws<ArgumentException>(() => new ValueSortedDictionary<T, int>(
            [new(stored, 7), new(probe, 7)], order, equality));
        var map = new ValueSortedDictionary<T, int>([new(stored, 7)], order, equality);
        Assert.False(map.TryGetValue(probe, out int missing));
        Assert.Equal(0, missing);
        Assert.Throws<ArgumentException>(() => map.Add(probe, 7));
        Assert.Throws<ArgumentException>(() => map.SetItem(probe, 8));
        var builder = map.ToBuilder();
        Assert.False(builder.TryGetValue(probe, out missing));
        Assert.Equal(0, missing);
        Assert.Throws<ArgumentException>(() => builder.TryAdd(probe, 7));
        Assert.Throws<ArgumentException>(() => builder[probe] = 8);
        Assert.Same(stored, Assert.Single(builder.Build()).Key);
        Assert.Equal(7, builder[stored]);
    }

    [Fact]
    public void Equal_instants_retain_the_first_offset_under_default_ordering()
    {
        var first = DateTimeOffset.MinValue;
        var alias = first.ToOffset(TimeSpan.FromHours(2));
        var set = new ValueSortedSet<DateTimeOffset>([first, alias]);
        var builder = set.ToBuilder();
        Assert.False(builder.Add(alias));
        Assert.Equal(first.Offset, Assert.Single(builder.Build()).Offset);
        Assert.True(builder.Remove(alias));
        Assert.True(builder.Add(alias));
        Assert.Equal(alias.Offset, Assert.Single(builder.Build()).Offset);
        Assert.Equal(first.Offset, Assert.Single(set).Offset);
    }

    [Fact]
    public void Sorted_array_build_checks_equal_keys_even_with_default_equality()
    {
        var first = DateTimeOffset.MinValue;
        var wallTime = Comparer<DateTimeOffset>.Create((a, b) => a.DateTime.CompareTo(b.DateTime));
        CheckBuild(first, first.AddHours(1), first.ToOffset(TimeSpan.FromHours(2)), wallTime);
        CheckBuild(new ExternalKey(1, 1), new ExternalKey(2, 2), new ExternalKey(3, 1),
            Comparer<ExternalKey>.Default);

        static void CheckBuild<T>(T first, T middle, T alias, IComparer<T> order) where T : notnull
        {
            var builder = new ValueDictionaryBuilder<T, int>(ValueDictionaryStorage.SortedArray, orderingComparer: order);
            builder.Add(first, 1);
            builder.Add(middle, 2);
            var before = builder.Build();
            builder.Add(alias, 3);
            Assert.Throws<ArgumentException>("items", () => builder.Build());
            Assert.True(builder.Remove(first));
            var after = Assert.IsType<ValueSortedArrayDictionary<T, int>>(builder.Build());
            Assert.Same(order, after.OrderingComparer);
            Assert.Equal(3, after[alias]);
            Assert.Equal(1, before[first]);
            Assert.Equal(2, before[middle]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hash_batches_preserve_representatives_and_isolate_each_result(bool customKeys)
    {
        IEqualityComparer<string> keys = customKeys ? new CollidingKeys() : EqualityComparer<string>.Default;
        var values = StringComparer.OrdinalIgnoreCase;
        var stored = new string('a', 2);
        var alias = new string(customKeys ? 'A' : 'a', 2);
        var source = new ValueHashDictionary<string, string>([new(stored, "one"), new("bb", "two")], keys, values);
        int hash = source.GetHashCode();
        var added = source.AddRange([new(alias, "ONE"), new("bb", "TWO")]);
        KeyValuePair<string, string>[] edits = [new(alias, "three"), new(alias, "four")];
        var changed = source.SetItems(edits);
        edits[1] = new("cc", "five");
        var grown = changed.SetItems(edits);
        Assert.Throws<ArgumentException>(() => source.AddRange([new("cc", "ok"), new(alias, "conflict")]));
        Assert.Throws<ArgumentNullException>(() => changed.SetItems([new(alias, "lost"), new(null!, "invalid")]));

        foreach (var map in new[] { added, changed, grown })
        {
            Assert.IsType<ValueHashDictionary<string, string>>(map);
            Assert.Same(keys, map.KeyComparer);
            Assert.Same(values, map.ValueComparer);
            Assert.True(map.TryGetKey(alias, out var actual));
            Assert.Same(stored, actual);
            Assert.True(values.Equals("two", map["bb"]));
        }
        Assert.Equal("five", grown["cc"]);
        Assert.Equal("three", grown[alias]);
        Assert.False(changed.ContainsKey("cc"));
        Assert.Equal("four", changed[alias]);
        Assert.True(source.Equals(added));
        Assert.Equal(hash, added.GetHashCode());
        Assert.False(source.ContainsKey("cc"));
        Assert.Equal("one", source[stored]);
    }

    private sealed class ReferenceKeys : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => ReferenceEquals(x, y);
        public int GetHashCode(string value) => value.GetHashCode();
        // Selecting a policy by reference must never call this overload.
        public override bool Equals(object? obj) => throw new InvalidOperationException();
        public override int GetHashCode() => base.GetHashCode();
    }

    private sealed class CollidingKeys : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Equals(x, y);
        public int GetHashCode(string value) => 0;
    }

    private sealed class ExternalKey(int rank, int id) : IComparable<ExternalKey>, IEquatable<ExternalKey>
    {
        private int Rank => rank;
        private int Id => id;
        public int CompareTo(ExternalKey? other) => other is null ? 1 : rank.CompareTo(other.Rank);
        public bool Equals(ExternalKey? other) => other is not null && id == other.Id;
        public override bool Equals(object? obj) => obj is ExternalKey other && Equals(other);
        public override int GetHashCode() => id;
    }
}
