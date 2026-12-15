using System.Collections.Immutable;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class OwnershipTransferTests
{
    [Fact]
    public void Unsafe_array_move_retains_policy_and_values_and_resets_the_source_variable()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        string?[] source = ["A", null, "b"];
        var moved = ValueArray<string?>.UnsafeMoveFrom(ref source, policy);
        var expected = new ValueList<string?>(["a", null, "B"], policy);
        int hash = moved.GetHashCode();

        Assert.Empty(source);
        Assert.Same(policy, moved.ElementComparer);
        Assert.Equal(new string?[] { "A", null, "b" }, moved.ToArray());
        Assert.True(moved.Equals(expected));
        Assert.Equal(expected.GetHashCode(), hash);

        source = ["replacement"];
        source[0] = "changed replacement";
        var edited = moved.SetItem(0, "next");
        Assert.Equal("next", edited[0]);
        Assert.Equal("A", moved[0]);
        Assert.Equal(hash, moved.GetHashCode());
    }

    [Fact]
    public void Unsafe_set_move_retains_representatives_and_comparer_and_allows_source_reuse()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var source = new HashSet<string?>(new string?[] { "A", "a", null, "b" }, policy);
        var moved = ValueHashSet<string?>.UnsafeMoveFrom(ref source);
        var expected = new ValueSet<string?>(new string?[] { "a", "B", null }, policy);
        int hash = moved.GetHashCode();

        Assert.Empty(source);
        Assert.Same(policy, source.Comparer);
        Assert.Same(policy, moved.ElementComparer);
        Assert.True(moved.Equals(expected));
        Assert.Equal(expected.GetHashCode(), hash);
        Assert.True(((IImmutableSet<string?>)moved).TryGetValue("a", out var actual));
        Assert.Equal("A", actual);

        source.Add("later");
        Assert.False(moved.Contains("later"));
        var edited = moved.Add("next").Remove("B");
        Assert.True(edited.Contains("NEXT"));
        Assert.False(edited.Contains("b"));
        Assert.True(moved.Contains("b"));
        Assert.Equal(hash, moved.GetHashCode());
    }

    [Fact]
    public void Unsafe_dictionary_move_retains_key_and_value_policies_and_allows_source_reuse()
    {
        var keyPolicy = StringComparer.OrdinalIgnoreCase;
        var valuePolicy = StringComparer.OrdinalIgnoreCase;
        var source = new Dictionary<string, string?>(keyPolicy) { ["A"] = "One", ["b"] = null };
        var moved = ValueHashDictionary<string, string?>.UnsafeMoveFrom(ref source, valuePolicy);
        var expected = new ValueDictionary<string, string?>([new("a", "one"), new("B", null)], keyPolicy, valuePolicy);
        int hash = moved.GetHashCode();

        Assert.Empty(source);
        Assert.Same(keyPolicy, source.Comparer);
        Assert.Same(keyPolicy, moved.KeyComparer);
        Assert.Same(valuePolicy, moved.ValueComparer);
        Assert.True(moved.Equals(expected));
        Assert.Equal(expected.GetHashCode(), hash);
        Assert.True(((IImmutableDictionary<string, string?>)moved).TryGetKey("a", out var actual));
        Assert.Equal("A", actual);

        source["A"] = "later";
        Assert.Equal("One", moved["a"]);
        var edited = moved.SetItem("B", "Two");
        Assert.Equal("Two", edited["b"]);
        Assert.Null(moved["b"]);
        Assert.Equal(hash, moved.GetHashCode());
    }

    [Fact]
    public void Unsafe_moves_reject_null_without_replacing_the_source()
    {
        int[] array = null!;
        HashSet<int> set = null!;
        Dictionary<int, int> dictionary = null!;

        Assert.Throws<ArgumentNullException>("source", () => ValueArray<int>.UnsafeMoveFrom(ref array));
        Assert.Throws<ArgumentNullException>("source", () => ValueHashSet<int>.UnsafeMoveFrom(ref set));
        Assert.Throws<ArgumentNullException>("source", () => ValueHashDictionary<int, int>.UnsafeMoveFrom(ref dictionary));
        Assert.Null(array);
        Assert.Null(set);
        Assert.Null(dictionary);
    }

    [Fact]
    public void Unsafe_empty_moves_keep_selected_policies_and_defaults()
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        string[] array = [];
        var set = new HashSet<string>(policy);
        var dictionary = new Dictionary<string, string>(policy);

        var movedArray = ValueArray<string>.UnsafeMoveFrom(ref array, policy);
        var movedSet = ValueHashSet<string>.UnsafeMoveFrom(ref set);
        var movedDictionary = ValueHashDictionary<string, string>.UnsafeMoveFrom(ref dictionary, policy);
        Assert.Empty(movedArray);
        Assert.Empty(movedSet);
        Assert.Empty(movedDictionary);
        Assert.Same(policy, movedArray.ElementComparer);
        Assert.Same(policy, movedSet.ElementComparer);
        Assert.Same(policy, movedDictionary.KeyComparer);
        Assert.Same(policy, movedDictionary.ValueComparer);

        var defaultArray = ValueArray<string>.UnsafeMoveFrom(ref array, comparer: null);
        var defaultValues = ValueHashDictionary<string, string>.UnsafeMoveFrom(ref dictionary, valueComparer: null);
        Assert.Same(EqualityComparer<string>.Default, defaultArray.ElementComparer);
        Assert.Same(policy, defaultValues.KeyComparer);
        Assert.Same(EqualityComparer<string>.Default, defaultValues.ValueComparer);
    }

    [Fact]
    public void Unsafe_hash_moves_do_not_rehash_or_compare_existing_entries()
    {
        var policy = new RecordingComparer();
        var set = new HashSet<int>(Enumerable.Range(0, 128), policy);
        var dictionary = new Dictionary<int, int>(policy);
        for (int i = 0; i < 128; i++) dictionary.Add(i, -i);

        policy.Reset();
        var movedSet = ValueHashSet<int>.UnsafeMoveFrom(ref set);
        var movedDictionary = ValueHashDictionary<int, int>.UnsafeMoveFrom(ref dictionary);
        Assert.Equal(0, policy.HashCalls);
        Assert.Equal(0, policy.EqualityCalls);
        Assert.Equal(128, movedSet.Count);
        Assert.Equal(128, movedDictionary.Count);
        Assert.Equal(Enumerable.Range(0, 128), movedSet.OrderBy(value => value));
        Assert.Equal(Enumerable.Range(0, 128).Select(i => new KeyValuePair<int, int>(i, -i)), movedDictionary.OrderBy(pair => pair.Key));
    }

    [Theory]
    [InlineData(ValueListStorage.Persistent)]
    [InlineData(ValueListStorage.Array)]
    public void List_move_clears_the_builder_and_preserves_both_old_and_moved_snapshots(ValueListStorage storage)
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var builder = new ValueListBuilder<string>(["A", "b"], storage, policy);
        var old = builder.Build();
        int oldHash = old.GetHashCode();
        builder[0] = "changed";
        var moved = builder.MoveToImmutable();
        int movedHash = moved.GetHashCode();

        Assert.Equal(new[] { "changed", "b" }, moved.ToArray());
        Assert.Same(policy, moved.ElementComparer);
        Assert.Empty(builder);
        Assert.Equal(storage, builder.Storage);
        Assert.Same(policy, builder.ElementComparer);
        Assert.Equal(storage == ValueListStorage.Array ? typeof(ValueArray<string>) : typeof(ValueList<string>), moved.GetType());
        var empty = builder.MoveToImmutable();
        Assert.Empty(empty);
        Assert.Same(policy, empty.ElementComparer);

        builder.Add("fresh");
        builder.AddRange(builder.Select(value => value.ToUpperInvariant()));
        Assert.Equal(new[] { "fresh", "FRESH" }, builder.Build().ToArray());
        builder.Clear();
        Assert.Equal(new[] { "A", "b" }, old.ToArray());
        Assert.Equal(new[] { "changed", "b" }, moved.ToArray());
        Assert.Equal(oldHash, old.GetHashCode());
        Assert.Equal(movedHash, moved.GetHashCode());
    }

    [Theory]
    [InlineData(ValueSetStorage.PersistentHash)]
    [InlineData(ValueSetStorage.Hash)]
    [InlineData(ValueSetStorage.Sorted)]
    [InlineData(ValueSetStorage.Frozen)]
    public void Set_move_retains_storage_and_policies_and_preserves_snapshots(ValueSetStorage storage)
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        var builder = new ValueSetBuilder<string>(["A", "b"], storage, policy, storage == ValueSetStorage.Sorted ? policy : null);
        var old = builder.Build();
        int oldHash = old.GetHashCode();
        builder.Add("C");
        var moved = builder.MoveToImmutable();
        int movedHash = moved.GetHashCode();

        Assert.Empty(builder);
        Assert.Equal(storage, builder.Storage);
        Assert.Same(policy, builder.ElementComparer);
        Assert.Same(policy, moved.ElementComparer);
        Assert.Equal(new[] { "A", "C", "b" }, moved.OrderBy(value => value, StringComparer.Ordinal).ToArray());
        Assert.Equal(old.GetType(), moved.GetType());
        if (storage == ValueSetStorage.Sorted)
            Assert.Same(policy, Assert.IsAssignableFrom<IValueSortedSet<string>>(moved).OrderingComparer);
        var empty = builder.MoveToImmutable();
        Assert.Empty(empty);
        Assert.Same(policy, empty.ElementComparer);

        builder.Add("fresh");
        bool containsEquivalentValue = builder.Contains("FRESH");
        Assert.True(containsEquivalentValue);
        Assert.Single(builder.Build());
        builder.Clear();
        Assert.Equal(new[] { "A", "b" }, old.OrderBy(value => value, StringComparer.Ordinal).ToArray());
        Assert.Equal(new[] { "A", "C", "b" }, moved.OrderBy(value => value, StringComparer.Ordinal).ToArray());
        Assert.Equal(oldHash, old.GetHashCode());
        Assert.Equal(movedHash, moved.GetHashCode());
    }

    [Theory]
    [InlineData(ValueDictionaryStorage.PersistentHash)]
    [InlineData(ValueDictionaryStorage.Hash)]
    [InlineData(ValueDictionaryStorage.Sorted)]
    [InlineData(ValueDictionaryStorage.SortedArray)]
    [InlineData(ValueDictionaryStorage.Frozen)]
    public void Dictionary_move_retains_storage_and_policies_and_preserves_snapshots(ValueDictionaryStorage storage)
    {
        var keyPolicy = StringComparer.OrdinalIgnoreCase;
        var valuePolicy = StringComparer.Ordinal;
        bool sorted = storage is ValueDictionaryStorage.Sorted or ValueDictionaryStorage.SortedArray;
        var builder = new ValueDictionaryBuilder<string, string>([new("A", "one"), new("b", "two")], storage, keyPolicy, valuePolicy, sorted ? keyPolicy : null);
        var old = builder.Build();
        int oldHash = old.GetHashCode();
        builder["A"] = "changed";
        var moved = builder.MoveToImmutable();
        int movedHash = moved.GetHashCode();

        Assert.Empty(builder);
        Assert.Equal(storage, builder.Storage);
        Assert.Same(keyPolicy, builder.KeyComparer);
        Assert.Same(valuePolicy, builder.ValueComparer);
        Assert.Same(keyPolicy, moved.KeyComparer);
        Assert.Same(valuePolicy, moved.ValueComparer);
        Assert.Equal("changed", moved["a"]);
        Assert.Equal("two", moved["B"]);
        Assert.Equal(old.GetType(), moved.GetType());
        if (sorted) Assert.Same(keyPolicy, Assert.IsAssignableFrom<IValueSortedDictionary<string, string>>(moved).OrderingComparer);
        var empty = builder.MoveToImmutable();
        Assert.Empty(empty);
        Assert.Same(keyPolicy, empty.KeyComparer);
        Assert.Same(valuePolicy, empty.ValueComparer);

        builder.Add("fresh", "value");
        Assert.Equal("value", builder["FRESH"]);
        Assert.Single(builder.Build());
        builder.Clear();
        Assert.Equal("one", old["a"]);
        Assert.Equal("changed", moved["a"]);
        Assert.Equal(oldHash, old.GetHashCode());
        Assert.Equal(movedHash, moved.GetHashCode());
    }

    [Fact]
    public void Array_builder_move_after_growth_and_removal_includes_only_live_elements()
    {
        var builder = new ValueListBuilder<int>([1, 2, 3], ValueListStorage.Array);
        builder.Add(4);
        var before = builder.Build();
        Assert.Equal(2, builder.RemoveAll(value => (value & 1) == 0));
        builder.InsertRange(1, [5, 6]);
        builder.RemoveRange(2, 1);
        var array = builder.ToValueArray();
        var list = builder.ToValueList();
        var moved = builder.MoveToImmutable();

        Assert.Equal(new[] { 1, 5, 3 }, moved.ToArray());
        Assert.True(moved.Equals(array));
        Assert.True(moved.Equals(list));
        Assert.Empty(builder);
        builder.Add(99);
        Assert.Equal(new[] { 1, 2, 3, 4 }, before.ToArray());
        Assert.Equal(new[] { 1, 5, 3 }, array.ToArray());
        Assert.Equal(new[] { 1, 5, 3 }, moved.ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void Array_builder_consumes_unknown_count_input_once_before_build_and_move(int count)
    {
        var values = Enumerable.Range(1, count).ToArray();
        var source = new SinglePassEnumerable<int>(values);
        var builder = new ValueListBuilder<int>(source, ValueListStorage.Array);
        Assert.Equal(1, source.EnumerationCount);
        Assert.Equal(1, source.DisposalCount);

        var old = builder.Build();
        builder.Add(99);
        var moved = builder.MoveToImmutable();
        var expected = values.Concat(new[] { 99 }).ToArray();
        Assert.Equal(values, old.ToArray());
        Assert.Equal(expected, moved.ToArray());
        Assert.Empty(builder);

        builder.Add(100);
        Assert.Equal(new[] { 100 }, builder.ToArray());
        Assert.Equal(values, old.ToArray());
        Assert.Equal(expected, moved.ToArray());
        Assert.Equal(1, source.EnumerationCount);
        Assert.Equal(1, source.DisposalCount);
    }

    [Theory]
    [InlineData(ValueSetStorage.Hash)]
    [InlineData(ValueSetStorage.Frozen)]
    public void Hash_backed_set_builder_rebuilds_a_native_source_when_the_comparer_changes(ValueSetStorage storage)
    {
        var source = new ValueHashSet<string>(["A", "a", "B"], StringComparer.Ordinal);
        int sourceHash = source.GetHashCode();
        var policy = StringComparer.OrdinalIgnoreCase;
        var builder = new ValueSetBuilder<string>(source, storage, policy);
        Assert.Same(policy, builder.ElementComparer);
        Assert.Equal(2, builder.Count);
        bool containsEquivalentValue = builder.Contains("b");
        Assert.True(containsEquivalentValue);
        Assert.False(builder.Add("a"));

        var old = builder.Build();
        Assert.Same(policy, old.ElementComparer);
        Assert.True(old.Equals(new ValueSet<string>(["a", "b"], policy)));
        builder.Add("C");
        var moved = builder.MoveToImmutable();
        Assert.Empty(builder);
        Assert.Same(policy, moved.ElementComparer);
        Assert.True(moved.Equals(new ValueSet<string>(["a", "b", "c"], policy)));
        builder.Add("fresh");
        Assert.True(old.Equals(new ValueSet<string>(["a", "b"], policy)));
        Assert.True(moved.Equals(new ValueSet<string>(["a", "b", "c"], policy)));

        Assert.Same(StringComparer.Ordinal, source.ElementComparer);
        Assert.Equal(new[] { "A", "B", "a" }, source.OrderBy(value => value, StringComparer.Ordinal).ToArray());
        Assert.Equal(sourceHash, source.GetHashCode());
    }

    [Theory]
    [InlineData(ValueListStorage.Persistent)]
    [InlineData(ValueListStorage.Array)]
    public void List_remove_all_reports_the_public_predicate_and_preserves_the_count_contract(ValueListStorage storage)
    {
        var builder = new ValueListBuilder<int>([1, 2, 3], storage);
        Assert.Throws<ArgumentNullException>("predicate", () => builder.RemoveAll(null!));
        Assert.Equal(new[] { 1, 2, 3 }, builder.ToArray());
        Assert.Equal(0, builder.RemoveAll(value => value == 9));
        Assert.Equal(3, builder.RemoveAll(_ => true));
        Assert.Empty(builder);
        Assert.Throws<ArgumentNullException>("predicate", () => builder.RemoveAll(null!));
        Assert.Equal(0, builder.RemoveAll(_ => true));
    }

    [Fact]
    public void Array_builder_remove_all_visits_each_live_element_once_and_preserves_survivor_order()
    {
        var builder = new ValueListBuilder<int>([1, 2, 3, 4, 5], ValueListStorage.Array);
        var old = builder.Build();
        var visited = new List<int>();
        int removed = builder.RemoveAll(value =>
        {
            visited.Add(value);
            return (value & 1) == 0;
        });
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, visited);
        Assert.Equal(2, removed);
        Assert.Equal(new[] { 1, 3, 5 }, builder.ToArray());
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, old.ToArray());
    }

    [Fact]
    public void Array_builder_range_validation_preserves_the_public_count_parameter_and_contents()
    {
        var builder = new ValueListBuilder<int>([1, 2, 3], ValueListStorage.Array);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => builder.RemoveRange(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>("count", () => builder.RemoveRange(0, -1));
        Assert.Throws<ArgumentException>(() => builder.RemoveRange(2, 2));
        Assert.Throws<ArgumentException>(() => builder.RemoveRange(4, 0));
        builder.RemoveRange(3, 0);
        Assert.Equal(new[] { 1, 2, 3 }, builder.MoveToImmutable().ToArray());
    }

    [Theory]
    [InlineData(ValueListStorage.Persistent)]
    [InlineData(ValueListStorage.Array)]
    public void List_builder_indexer_rejects_invalid_indices_with_the_public_index_parameter(ValueListStorage storage)
    {
        var builder = new ValueListBuilder<int>([1, 2, 3], storage);
        foreach (int index in new[] { -1, builder.Count, int.MaxValue })
        {
            Assert.Throws<ArgumentOutOfRangeException>("index", () => builder[index]);
            Assert.Throws<ArgumentOutOfRangeException>("index", () => builder[index] = 99);
        }
        Assert.Equal(new[] { 1, 2, 3 }, builder.ToArray());
        builder.MoveToImmutable();
        Assert.Throws<ArgumentOutOfRangeException>("index", () => builder[0]);
        Assert.Throws<ArgumentOutOfRangeException>("index", () => builder[0] = 99);
    }

    [Theory]
    [InlineData(ValueListStorage.Persistent)]
    [InlineData(ValueListStorage.Array)]
    public void List_builder_copy_to_validates_public_parameters_and_destination_capacity(ValueListStorage storage)
    {
        var builder = new ValueListBuilder<int>([1, 2, 3], storage);
        Assert.Throws<ArgumentNullException>("array", () => builder.CopyTo(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>("index", () => builder.CopyTo(new int[3], -1));
        Assert.Throws<ArgumentException>("array", () => builder.CopyTo(new int[2], 0));
        Assert.Throws<ArgumentException>("array", () => builder.CopyTo(new int[3], 1));
        Assert.Throws<ArgumentException>("array", () => builder.CopyTo(new int[3], int.MaxValue));
        int[] output = [9, 0, 0, 0, 8];
        builder.CopyTo(output, 1);
        Assert.Equal(new[] { 9, 1, 2, 3, 8 }, output);
        builder.Clear();
        builder.CopyTo([], 0);
        Assert.Throws<ArgumentException>("array", () => builder.CopyTo([], 1));
    }

    [Theory]
    [InlineData("range")]
    [InlineData("predicate")]
    public void Array_builder_releases_removed_object_references(string operation)
    {
        var (builder, removed) = CreateBuilderAfterRemoval(operation);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.All(removed, value => Assert.False(value.IsAlive));
        Assert.Equal(new[] { 1, 2 }, builder.Select(value => value.Id).ToArray());
        GC.KeepAlive(builder);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static (ValueListBuilder<Payload> Builder, WeakReference[] Removed) CreateBuilderAfterRemoval(string operation)
    {
        Payload[] values = [new(1), new(2), new(3), new(4)];
        var removed = new[] { new WeakReference(values[2]), new WeakReference(values[3]) };
        var builder = new ValueListBuilder<Payload>(values, ValueListStorage.Array);
        if (operation == "range") builder.RemoveRange(2, 2);
        else builder.RemoveAll(value => value.Id >= 3);
        return (builder, removed);
    }

    private sealed class Payload(int id)
    {
        public int Id { get; } = id;
    }

    private sealed class SinglePassEnumerable<T>(T[] values) : IEnumerable<T>
    {
        public int EnumerationCount { get; private set; }
        public int DisposalCount { get; private set; }
        public IEnumerator<T> GetEnumerator()
        {
            if (++EnumerationCount != 1) throw new InvalidOperationException("Input may only be enumerated once.");
            return Enumerate().GetEnumerator();
        }
        private IEnumerable<T> Enumerate()
        {
            try { foreach (var value in values) yield return value; }
            finally { DisposalCount++; }
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

#if !NETFRAMEWORK
    [Theory]
    [InlineData("array")]
    [InlineData("set")]
    [InlineData("dictionary")]
    [InlineData("array-builder")]
    [InlineData("set-builder")]
    [InlineData("dictionary-builder")]
    public void Ownership_transfer_allocation_does_not_grow_with_source_size(string kind)
    {
        for (int warmup = 0; warmup < 8; warmup++)
        {
            MeasureTransfer(kind, 16);
            MeasureTransfer(kind, 4096);
        }
        long smallBytes = long.MaxValue;
        long largeBytes = long.MaxValue;
        for (int sample = 0; sample < 8; sample++)
        {
            if ((sample & 1) == 0)
            {
                smallBytes = Math.Min(smallBytes, MeasureTransfer(kind, 16));
                largeBytes = Math.Min(largeBytes, MeasureTransfer(kind, 4096));
            }
            else
            {
                largeBytes = Math.Min(largeBytes, MeasureTransfer(kind, 4096));
                smallBytes = Math.Min(smallBytes, MeasureTransfer(kind, 16));
            }
        }
        // Bounded detection of an accidental full copy; no wall-clock or exact wrapper-size contract.
        Assert.True(largeBytes <= smallBytes,
            $"{kind} transfer allocated {smallBytes} bytes at 16 elements and {largeBytes} bytes at 4096 elements.");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static long MeasureTransfer(string kind, int count)
    {
        int[] array = [];
        HashSet<int>? set = null;
        Dictionary<int, int>? dictionary = null;
        ValueListBuilder<int>? listBuilder = null;
        ValueSetBuilder<int>? setBuilder = null;
        ValueDictionaryBuilder<int, int>? dictionaryBuilder = null;
        var input = Enumerable.Range(0, count).ToArray();
        switch (kind)
        {
            case "array": array = input; break;
            case "set": set = new HashSet<int>(input); break;
            case "dictionary": dictionary = input.ToDictionary(value => value); break;
            case "array-builder": listBuilder = new ValueListBuilder<int>(input, ValueListStorage.Array); break;
            case "set-builder": setBuilder = new ValueSetBuilder<int>(input, ValueSetStorage.Hash); break;
            case "dictionary-builder": dictionaryBuilder = new ValueDictionaryBuilder<int, int>(input.Select(value => new KeyValuePair<int, int>(value, value)), ValueDictionaryStorage.Hash); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        object snapshot = kind switch
        {
            "array" => ValueArray<int>.UnsafeMoveFrom(ref array),
            "set" => MoveSet(ref set),
            "dictionary" => MoveDictionary(ref dictionary),
            "array-builder" => listBuilder!.MoveToImmutable(),
            "set-builder" => setBuilder!.MoveToImmutable(),
            "dictionary-builder" => dictionaryBuilder!.MoveToImmutable(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        int actualCount = snapshot is IReadOnlyCollection<int> values ? values.Count
            : ((IReadOnlyCollection<KeyValuePair<int, int>>)snapshot).Count;
        Assert.Equal(count, actualCount);
        GC.KeepAlive(snapshot);
        return bytes;
    }

    private static ValueHashSet<int> MoveSet(ref HashSet<int>? source)
    {
        var owned = source!;
        var snapshot = ValueHashSet<int>.UnsafeMoveFrom(ref owned);
        source = owned;
        return snapshot;
    }

    private static ValueHashDictionary<int, int> MoveDictionary(ref Dictionary<int, int>? source)
    {
        var owned = source!;
        var snapshot = ValueHashDictionary<int, int>.UnsafeMoveFrom(ref owned);
        source = owned;
        return snapshot;
    }
#endif

    private sealed class RecordingComparer : IEqualityComparer<int>
    {
        public int HashCalls { get; private set; }
        public int EqualityCalls { get; private set; }
        public bool Equals(int left, int right) { EqualityCalls++; return left == right; }
        public int GetHashCode(int value) { HashCalls++; return value; }
        public void Reset() { HashCalls = 0; EqualityCalls = 0; }
    }
}
