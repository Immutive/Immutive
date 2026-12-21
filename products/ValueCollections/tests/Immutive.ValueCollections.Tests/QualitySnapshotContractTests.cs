using System.Collections;
using System.Collections.Immutable;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class QualitySnapshotContractTests
{
    // Every hash collides, while ordering and equality still describe one valid domain.
    private sealed class CollisionPolicy : IEqualityComparer<string>, IComparer<string>
    {
        public bool Equals(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Equals(x, y);
        public int GetHashCode(string value) => 0;
        public int Compare(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Compare(x, y);
    }

    [Theory]
    [InlineData(0)] // Persistent hash
    [InlineData(1)] // Copied hash
    [InlineData(2)] // Sorted tree
    [InlineData(3)] // Sorted arrays
    [InlineData(4)] // Frozen
    [InlineData(5)] // Insertion ordered
    public void Branches_from_old_snapshots_preserve_cached_hashes_and_captured_public_views(int kind)
    {
        const int seed = 73421;
        var random = new Random(seed);
        var policy = new CollisionPolicy();
        var history = new List<MapSnapshot>
        {
            Capture(CreateMap(kind, [new("A", 1), new("b", 2)], policy),
                [new("A", 1), new("b", 2)])
        };

        for (int step = 0; step < 45; step++)
        {
            // Reuse arbitrary ancestors, including the original, instead of one version chain.
            int parentIndex = step % 5 == 0 ? 0 : random.Next(history.Count);
            var parent = history[parentIndex];
            var model = parent.Model.ToList();
            string key = "k" + random.Next(7);
            IImmutableDictionary<string, int> next;
            switch (step % 9)
            {
                case 0:
                    next = parent.Map.SetItem(key.ToUpperInvariant(), step);
                    Set(model, key.ToUpperInvariant(), step, policy);
                    break;
                case 1:
                    next = parent.Map.Remove(key.ToUpperInvariant());
                    Remove(model, key, policy);
                    break;
                case 2:
                    string added = "branch" + step;
                    next = parent.Map.AddRange([new(added, step), new(added.ToUpperInvariant(), step)]);
                    model.Add(new(added, step));
                    break;
                case 3:
                    next = parent.Map.SetItems([new(key, step), new(key.ToUpperInvariant(), step + 1)]);
                    Set(model, key, step + 1, policy);
                    break;
                case 4:
                    next = parent.Map.RemoveRange([key, "missing", key.ToUpperInvariant()]);
                    Remove(model, key, policy);
                    break;
                case 5:
                    next = BuildBranchThenReuseBuilder(parent.Map, key, step);
                    Set(model, key, step, policy);
                    break;
                case 6:
                    next = parent.Map.Clear();
                    model.Clear();
                    break;
                case 7:
                    string inserted = "insert" + step;
                    int index = random.Next(model.Count + 1);
                    if (parent.Map is IValueOrderedDictionary<string, int> ordered)
                    {
                        next = ordered.Insert(index, inserted, step);
                        model.Insert(index, new(inserted, step));
                    }
                    else
                    {
                        next = parent.Map.Add(inserted, step);
                        model.Add(new(inserted, step));
                    }
                    break;
                default:
                    if (model.Count == 0) next = parent.Map.Remove("missing");
                    else
                    {
                        int removed = random.Next(model.Count);
                        next = parent.Map is IValueOrderedDictionary<string, int> positions
                            ? positions.RemoveAt(removed)
                            : parent.Map.Remove(model[removed].Key);
                        model.RemoveAt(removed);
                    }
                    break;
            }

            Assert.Equal(parent.Map.GetType(), next.GetType());
            history.Add(Capture(next, model.ToArray()));
            foreach (var snapshot in history) ValidateSnapshot(snapshot, kind, policy);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Map_constructors_and_standard_bulk_operations_consume_single_pass_input_once(int kind)
    {
        var policy = new CollisionPolicy();
        KeyValuePair<string, int>[] original = [new("B", 1), new("a", 2), new("b", 1)];
        var input = new SinglePass<KeyValuePair<string, int>>(original);
        var source = CreateMap(kind, input, policy);
        AssertConsumed(input);

        var builderInput = new SinglePass<KeyValuePair<string, int>>(original);
        var built = BuildInput(kind, builderInput, policy);
        AssertConsumed(builderInput);
        Assert.True(object.Equals(source, built));
        int originalHash = source.GetHashCode();

        var additions = new SinglePass<KeyValuePair<string, int>>([new("C", 3), new("c", 3)]);
        var added = source.AddRange(additions);
        AssertConsumed(additions);
        Assert.Equal(3, added.Count);

        var updates = new SinglePass<KeyValuePair<string, int>>([new("b", 4), new("B", 5)]);
        var updated = added.SetItems(updates);
        AssertConsumed(updates);
        Assert.Equal(5, updated["b"]);

        var removals = new SinglePass<string>(["missing", "C", "c"]);
        var removed = updated.RemoveRange(removals);
        AssertConsumed(removals);
        Assert.Equal(2, removed.Count);
        Assert.False(removed.ContainsKey("c"));

        // Self-input is stable for immutable sources, including captured key views.
        Assert.True(object.Equals(source, source.AddRange(source)));
        Assert.True(object.Equals(source, source.SetItems(source)));
        Assert.Empty(source.RemoveRange(source.Keys));
        Assert.Equal(2, source.Count);
        Assert.Equal(1, source["b"]);
        Assert.Equal(originalHash, source.GetHashCode());

        var conflicting = new SinglePass<KeyValuePair<string, int>>([new("new", 7), new("b", 99)]);
        Assert.Throws<ArgumentException>(() => source.AddRange(conflicting));
        AssertConsumed(conflicting);
        Assert.Equal(2, source.Count);
        Assert.False(source.ContainsKey("new"));
        Assert.Equal(originalHash, source.GetHashCode());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ordered_construction_accepts_single_pass_input_with_or_without_a_known_count(bool knownCount)
    {
        var policy = new CollisionPolicy();
        KeyValuePair<string, int>[] data = [new("B", 1), new("a", 2), new("b", 1)];
        SinglePass<KeyValuePair<string, int>> source = knownCount ? new CountedSinglePass<KeyValuePair<string, int>>(data) : new(data);
        var value = new ValueOrderedDictionary<string, int>(source, policy);
        AssertConsumed(source);
        Assert.Equal(new[] { "B", "a" }, value.Keys);
        Assert.Equal(new[] { 1, 2 }, value.Values);

        SinglePass<KeyValuePair<string, int>> builderSource = knownCount ? new CountedSinglePass<KeyValuePair<string, int>>(data) : new(data);
        var builder = new ValueOrderedDictionaryBuilder<string, int>(builderSource, policy);
        AssertConsumed(builderSource);
        var snapshot = builder.Build();
        builder["B"] = 3;
        Assert.Equal(value, snapshot);
        Assert.Equal(1, snapshot.GetAt(0).Value);
        Assert.Equal(3, builder.GetAt(0).Value);
    }

    public static IEnumerable<object[]> DictionarySelfInputs()
    {
        foreach (ValueDictionaryStorage storage in Enum.GetValues(typeof(ValueDictionaryStorage)))
        foreach (string operation in new[] { "AddRange", "SetItems", "AddProjection", "SetProjection" })
            yield return [storage, operation];
    }

    [Theory]
    [MemberData(nameof(DictionarySelfInputs))]
    public void Dictionary_builder_bulk_operations_accept_their_own_finite_views(ValueDictionaryStorage storage, string operation)
    {
        var policy = new CollisionPolicy();
        KeyValuePair<string, int>[] data = [new("A", 1), new("b", 2), new("C", 3)];
        var builder = new ValueDictionaryBuilder<string, int>(data, storage, policy,
            orderingComparer: storage is ValueDictionaryStorage.Sorted or ValueDictionaryStorage.SortedArray ? policy : null);
        var old = builder.Build();
        int hash = old.GetHashCode();
        switch (operation)
        {
            case "AddRange": builder.AddRange(builder); break;
            case "SetItems": builder.SetItems(builder); break;
            case "AddProjection":
                builder.AddRange(builder.Select(pair => new KeyValuePair<string, int>(pair.Key + "x", pair.Value + 10)));
                break;
            case "SetProjection":
                builder.SetItems(builder.Select(pair => new KeyValuePair<string, int>(pair.Key.ToLowerInvariant(), pair.Value + 10)));
                break;
            default: throw new InvalidOperationException(operation);
        }

        Assert.Equal(operation == "AddProjection" ? 6 : 3, builder.Count);
        foreach (var pair in data)
        {
            Assert.Equal(pair.Value + (operation == "SetProjection" ? 10 : 0), builder[pair.Key]);
            if (operation == "AddProjection") Assert.Equal(pair.Value + 10, builder[pair.Key + "x"]);
            Assert.Equal(pair.Value, old[pair.Key]);
        }
        Assert.Equal(3, old.Count);
        Assert.Equal(hash, old.GetHashCode());
    }

    public static IEnumerable<object[]> ListSelfInputs()
    {
        foreach (ValueListStorage storage in Enum.GetValues(typeof(ValueListStorage)))
        foreach (string operation in new[] { "AddRange", "InsertRange", "AddProjection", "InsertProjection" })
            yield return [storage, operation];
    }

    [Theory]
    [MemberData(nameof(ListSelfInputs))]
    public void List_builder_bulk_operations_accept_their_own_finite_views(ValueListStorage storage, string operation)
    {
        var builder = new ValueListBuilder<int>([1, 2, 3], storage);
        var old = builder.Build();
        int hash = old.GetHashCode();
        bool projection = operation.EndsWith("Projection", StringComparison.Ordinal);
        bool insert = operation.StartsWith("Insert", StringComparison.Ordinal);
        IEnumerable<int> source = projection ? builder.Select(value => value + 10) : builder;
        int[] added = projection ? [11, 12, 13] : [1, 2, 3];
        var expected = new List<int> { 1, 2, 3 };
        if (insert)
        {
            expected.InsertRange(1, added);
            builder.InsertRange(1, source);
        }
        else
        {
            expected.AddRange(added);
            builder.AddRange(source);
        }
        Assert.Equal(expected, builder.ToArray());
        Assert.Equal(new[] { 1, 2, 3 }, old.ToArray());
        Assert.Equal(hash, old.GetHashCode());
    }

    public static IEnumerable<object[]> SetSelfInputs()
    {
        foreach (ValueSetStorage storage in Enum.GetValues(typeof(ValueSetStorage)))
        foreach (string operation in new[] { "Union", "Intersect", "Except", "SymmetricExcept" })
        foreach (bool projection in new[] { false, true })
            yield return [storage, operation, projection];
    }

    [Theory]
    [MemberData(nameof(SetSelfInputs))]
    public void Set_builder_bulk_operations_accept_their_own_finite_views(ValueSetStorage storage, string operation, bool projection)
    {
        int[] data = [1, 2, 3];
        var builder = new ValueSetBuilder<int>(data, storage);
        var old = builder.Build();
        int hash = old.GetHashCode();
        IEnumerable<int> input = projection ? Project(builder, operation) : builder;
        int[] expectedInput = projection ? Project(data, operation).ToArray() : data;
        var expected = new HashSet<int>(data);
        switch (operation)
        {
            case "Union": expected.UnionWith(expectedInput); builder.UnionWith(input); break;
            case "Intersect": expected.IntersectWith(expectedInput); builder.IntersectWith(input); break;
            case "Except": expected.ExceptWith(expectedInput); builder.ExceptWith(input); break;
            case "SymmetricExcept": expected.SymmetricExceptWith(expectedInput); builder.SymmetricExceptWith(input); break;
            default: throw new InvalidOperationException(operation);
        }
        Assert.Equal(expected.Count, builder.Count);
        Assert.True(builder.SetEquals(expected));
        Assert.True(old.SetEquals(data));
        Assert.Equal(hash, old.GetHashCode());

        static IEnumerable<int> Project(IEnumerable<int> values, string operation) => operation switch
        {
            "Union" => values.Select(value => value + 10),
            "SymmetricExcept" => values.Select(value => value == 2 ? value : value + 10),
            _ => values.Where(value => value != 2)
        };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ordered_enumerators_obey_the_documented_current_and_reset_states(bool mutable)
    {
        KeyValuePair<string, int>[] expected = [new("a", 1), new("b", 2)];
        var builder = new ValueOrderedDictionaryBuilder<string, int>(expected);
        IEnumerable<KeyValuePair<string, int>> source = mutable ? builder : builder.Build();
        using var generic = source.GetEnumerator();
        IEnumerator nongeneric = generic;
        Assert.Equal(default(KeyValuePair<string, int>), generic.Current);
        Assert.Throws<InvalidOperationException>(() => { _ = nongeneric.Current; });
        Assert.True(generic.MoveNext());
        Assert.Equal(expected[0], generic.Current);
        nongeneric.Reset();
        Assert.Equal(default(KeyValuePair<string, int>), generic.Current);
        Assert.Throws<InvalidOperationException>(() => { _ = nongeneric.Current; });

        foreach (var pair in expected)
        {
            Assert.True(generic.MoveNext());
            Assert.Equal(pair, generic.Current);
            Assert.Equal(pair, (KeyValuePair<string, int>)nongeneric.Current);
        }
        Assert.False(generic.MoveNext());
        Assert.False(generic.MoveNext());
        Assert.Equal(default(KeyValuePair<string, int>), generic.Current);
        Assert.Throws<InvalidOperationException>(() => { _ = nongeneric.Current; });
        nongeneric.Reset();
        Assert.Equal(expected, EnumerateNonGeneric<KeyValuePair<string, int>>(source));
        Assert.True(generic.MoveNext());
        Assert.Equal(expected[0], generic.Current);
    }

    [Theory]
    [InlineData("replace-append")]
    [InlineData("append-remove")]
    [InlineData("insert-replace")]
    [InlineData("remove-append")]
    [InlineData("clear-append")]
    public void Mixed_edits_cannot_restore_a_builder_enumerator(string operations)
    {
        var builder = new ValueOrderedDictionaryBuilder<string, int>([new("a", 1), new("b", 2)]);
        using var enumerator = ((IEnumerable<KeyValuePair<string, int>>)builder).GetEnumerator();
        IEnumerator nongeneric = enumerator;
        Assert.True(enumerator.MoveNext());
        switch (operations)
        {
            case "replace-append": builder["a"] = 7; builder.Add("c", 3); break;
            case "append-remove": builder.Add("c", 3); builder.Remove("b"); break;
            case "insert-replace": builder.Insert(1, "c", 3); builder["a"] = 7; break;
            case "remove-append": builder.RemoveAt(1); builder.Add("c", 3); break;
            case "clear-append": builder.Clear(); builder.Add("c", 3); break;
            default: throw new InvalidOperationException(operations);
        }
        Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
        Assert.Throws<InvalidOperationException>(() => nongeneric.Reset());
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("append")]
    [InlineData("insert")]
    [InlineData("remove")]
    [InlineData("removeAt")]
    [InlineData("clear")]
    public void Successful_ordered_builder_edits_invalidate_move_next_and_reset_but_not_snapshot_enumeration(string operation)
    {
        KeyValuePair<string, int>[] original = [new("a", 1), new("b", 2)];
        var builder = new ValueOrderedDictionaryBuilder<string, int>(original);
        var snapshot = builder.Build();
        using var stable = ((IEnumerable<KeyValuePair<string, int>>)snapshot).GetEnumerator();
        using var mutable = ((IEnumerable<KeyValuePair<string, int>>)builder).GetEnumerator();
        IEnumerator resettable = mutable;
        Assert.True(mutable.MoveNext());
        switch (operation)
        {
            case "replace": builder["a"] = 10; break;
            case "append": builder.Add("c", 3); break;
            case "insert": builder.Insert(1, "c", 3); break;
            case "remove": Assert.True(builder.Remove("a")); break;
            case "removeAt": builder.RemoveAt(0); break;
            case "clear": builder.Clear(); break;
            default: throw new InvalidOperationException(operation);
        }
        Assert.Throws<InvalidOperationException>(() => mutable.MoveNext());
        Assert.Throws<InvalidOperationException>(() => resettable.Reset());
        var observed = new List<KeyValuePair<string, int>>();
        while (stable.MoveNext()) observed.Add(stable.Current);
        Assert.Equal(original, observed);
    }

    private static IImmutableDictionary<string, int> CreateMap(int kind,
        IEnumerable<KeyValuePair<string, int>> source, CollisionPolicy policy) => kind switch
    {
        0 => new ValueDictionary<string, int>(source, policy),
        1 => new ValueHashDictionary<string, int>(source, policy),
        2 => new ValueSortedDictionary<string, int>(source, policy, policy),
        3 => new ValueSortedArrayDictionary<string, int>(source, policy, policy),
        4 => new ValueFrozenDictionary<string, int>(source, policy),
        5 => new ValueOrderedDictionary<string, int>(source, policy),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static IImmutableDictionary<string, int> BuildInput(int kind,
        IEnumerable<KeyValuePair<string, int>> source, CollisionPolicy policy)
    {
        if (kind == 5) return new ValueOrderedDictionaryBuilder<string, int>(source, policy).Build();
        var storage = kind switch
        {
            0 => ValueDictionaryStorage.PersistentHash,
            1 => ValueDictionaryStorage.Hash,
            2 => ValueDictionaryStorage.Sorted,
            3 => ValueDictionaryStorage.SortedArray,
            4 => ValueDictionaryStorage.Frozen,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return new ValueDictionaryBuilder<string, int>(source, storage, policy,
            orderingComparer: kind is 2 or 3 ? policy : null).Build();
    }

    private static IImmutableDictionary<string, int> BuildBranchThenReuseBuilder(
        IImmutableDictionary<string, int> parent, string key, int value)
    {
        if (parent is IValueOrderedDictionary<string, int> ordered)
        {
            var builder = ordered.ToBuilder();
            builder[key] = value;
            var snapshot = builder.Build();
            builder.Clear();
            builder.Add("discarded", -1);
            _ = builder.Build();
            return snapshot;
        }
        var ordinary = ((IValueDictionary<string, int>)parent).ToBuilder();
        ordinary[key] = value;
        var result = ordinary.Build();
        ordinary.Clear();
        ordinary.Add("discarded", -1);
        _ = ordinary.Build();
        return result;
    }

    private sealed record MapSnapshot(IImmutableDictionary<string, int> Map,
        KeyValuePair<string, int>[] Model, KeyValuePair<string, int>[] Pairs,
        IEnumerable<string> Keys, IEnumerable<int> Values, int Hash);

    private static MapSnapshot Capture(IImmutableDictionary<string, int> map, KeyValuePair<string, int>[] model)
        => new(map, model, map.ToArray(), map.Keys, map.Values, map.GetHashCode());

    private static void ValidateSnapshot(MapSnapshot snapshot, int kind, CollisionPolicy policy)
    {
        Assert.Equal(snapshot.Model.Length, snapshot.Map.Count);
        foreach (var pair in snapshot.Model)
        {
            string lookup = pair.Key.ToUpperInvariant();
            Assert.True(snapshot.Map.ContainsKey(lookup));
            Assert.True(snapshot.Map.TryGetValue(lookup, out int actual));
            Assert.Equal(pair.Value, actual);
            Assert.Equal(pair.Value, snapshot.Map[lookup]);
            Assert.True(snapshot.Map.TryGetKey(lookup, out var representative));
            Assert.True(policy.Equals(pair.Key, representative));
        }
        Assert.False(snapshot.Map.TryGetValue("missing", out int absent));
        Assert.Equal(0, absent);
        Assert.Equal(snapshot.Pairs, snapshot.Map.ToArray());
        Assert.Equal(snapshot.Pairs, EnumerateNonGeneric<KeyValuePair<string, int>>(snapshot.Map));
        Assert.Equal(snapshot.Pairs.Select(pair => pair.Key), snapshot.Keys);
        Assert.Equal(snapshot.Pairs.Select(pair => pair.Value), snapshot.Values);
        Assert.Equal(snapshot.Hash, snapshot.Map.GetHashCode());
        var independent = CreateMap(kind, snapshot.Model, policy);
        Assert.True(object.Equals(snapshot.Map, independent));
        Assert.True(object.Equals(independent, snapshot.Map));
        Assert.Equal(independent.GetHashCode(), snapshot.Map.GetHashCode());

        if (snapshot.Map is IValueDictionary<string, int> dictionary)
        {
            Assert.Same(policy, dictionary.KeyComparer);
            Assert.Same(EqualityComparer<int>.Default, dictionary.ValueComparer);
        }
        if (snapshot.Map is IValueOrderedDictionary<string, int> ordered)
        {
            Assert.Same(policy, ordered.KeyComparer);
            Assert.Equal(snapshot.Model, ordered.ToArray());
            for (int i = 0; i < ordered.Count; i++) Assert.Equal(snapshot.Model[i], ordered.GetAt(i));
        }
        if (snapshot.Map is ValueSortedArrayDictionary<string, int> array)
        {
            for (int i = 0; i < array.Count; i++) Assert.Equal(snapshot.Pairs[i], array.GetAt(i));
        }
    }

    private static void Set(List<KeyValuePair<string, int>> model, string key, int value, CollisionPolicy policy)
    {
        int index = model.FindIndex(pair => policy.Equals(pair.Key, key));
        if (index < 0) model.Add(new(key, value));
        else model[index] = new(model[index].Key, value);
    }

    private static void Remove(List<KeyValuePair<string, int>> model, string key, CollisionPolicy policy)
    {
        int index = model.FindIndex(pair => policy.Equals(pair.Key, key));
        if (index >= 0) model.RemoveAt(index);
    }

    private static T[] EnumerateNonGeneric<T>(IEnumerable source)
    {
        var values = new List<T>();
        var enumerator = source.GetEnumerator();
        try { while (enumerator.MoveNext()) values.Add((T)enumerator.Current!); }
        finally { (enumerator as IDisposable)?.Dispose(); }
        return values.ToArray();
    }

    private class SinglePass<T>(T[] data) : IEnumerable<T>
    {
        public int EnumerationCount { get; private set; }
        public int DisposalCount { get; private set; }
        public IEnumerator<T> GetEnumerator()
        {
            if (++EnumerationCount != 1) throw new InvalidOperationException("Input may only be enumerated once.");
            return Enumerate();
        }
        private IEnumerator<T> Enumerate()
        {
            try { foreach (var item in data) yield return item; }
            finally { DisposalCount++; }
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class CountedSinglePass<T>(T[] data) : SinglePass<T>(data), IReadOnlyCollection<T>
    {
        public int Count { get; } = data.Length;
    }

    private static void AssertConsumed<T>(SinglePass<T> source)
    {
        Assert.Equal(1, source.EnumerationCount);
        Assert.Equal(1, source.DisposalCount);
    }
}
