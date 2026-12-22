using FsCheck.Xunit;
using Xunit;
using Xunit.Abstractions;

namespace Immutive.ValueCollections.Tests;

public sealed class BuilderModelProperties
{
    private const string Gamma = "11400714819323198485";
    private static readonly StringComparer Values = StringComparer.OrdinalIgnoreCase;

    // All keys collide. Ordering is descending, and its zero classes agree with equality.
    private sealed class KeyPolicy : IEqualityComparer<string>, IComparer<string>
    {
        public bool Equals(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Equals(x, y);
        public int GetHashCode(string value) => 0;
        public int Compare(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Compare(y, x);
    }

    // FsCheck shrinks both arrays: deleting commands shortens the history, while shrinking
    // data simplifies keys, values, positions, and the ancestor chosen by a branch command.
    // List projections contribute at most three items, and set projections toggle a suffix
    // within a 16-key domain, so no command grows a buffer exponentially. Retain snapshots
    // every fourth command and check them after every edit.
    [Property(MaxTest = 100, StartSize = 1, EndSize = 48, Replay = "2026121501," + Gamma)]
    public void Lists_match_a_mutable_model_across_builds_and_ancestor_branches(int[] commands, int[] data)
    {
        foreach (ValueListStorage storage in Enum.GetValues(typeof(ValueListStorage)))
        {
            var builder = new ValueListBuilder<string?>(storage, Values);
            var model = new List<string?>();
            var history = new List<(IValueList<string?> Snapshot, string?[] Model, int Hash)>();

            void Remember()
            {
                var snapshot = builder.Build();
                history.Add((snapshot, model.ToArray(), snapshot.GetHashCode()));
            }

            void Verify()
            {
                Assert.Equal(storage, builder.Storage);
                Assert.Same(Values, builder.ElementComparer);
                Assert.False(builder.IsReadOnly);
                Assert.Equal(model.Count, builder.Count);
                Assert.Equal(model, builder.ToArray());
                for (int i = 0; i < model.Count; i++) Assert.Equal(model[i], builder[i]);
                foreach (var saved in history)
                {
                    Assert.Same(Values, saved.Snapshot.ElementComparer);
                    Assert.Equal(saved.Model.Length, saved.Snapshot.Count);
                    Assert.Equal(saved.Model, saved.Snapshot.ToArray());
                    Assert.Equal(saved.Hash, saved.Snapshot.GetHashCode());
                }
            }

            Remember();
            Verify();
            for (int step = 0; step < commands.Length; step++)
            {
                int argument = Argument(data, step);
                string? value = Value(argument);
                int operation = Mod(commands[step], 13);
                switch (operation)
                {
                    case 0:
                        builder.Add(value);
                        model.Add(value);
                        break;
                    case 1:
                        int inserted = Mod(argument, model.Count + 1);
                        builder.Insert(inserted, value);
                        model.Insert(inserted, value);
                        break;
                    case 2:
                        if (model.Count == 0)
                            Assert.Throws<ArgumentOutOfRangeException>(() => builder[0] = value);
                        else
                        {
                            int replaced = Mod(argument, model.Count);
                            builder[replaced] = value;
                            model[replaced] = value;
                        }
                        break;
                    case 3:
                        int removed = model.FindIndex(item => Values.Equals(item, value));
                        Assert.Equal(removed >= 0, builder.Remove(value));
                        if (removed >= 0) model.RemoveAt(removed);
                        break;
                    case 4:
                        if (model.Count == 0)
                            Assert.Throws<ArgumentOutOfRangeException>(() => builder.RemoveAt(0));
                        else
                        {
                            int index = Mod(argument, model.Count);
                            builder.RemoveAt(index);
                            model.RemoveAt(index);
                        }
                        break;
                    case 5:
                        string?[] added = [value, AlternateCase(value), null];
                        builder.AddRange(added);
                        model.AddRange(added);
                        break;
                    case 6:
                        int position = Mod(argument, model.Count + 1);
                        var insertedItems = model.Take(3).Select(ChangeValue).ToArray();
                        builder.InsertRange(position, builder.Take(3).Select(ChangeValue));
                        model.InsertRange(position, insertedItems);
                        break;
                    case 7:
                        int start = Mod(argument, model.Count + 1);
                        int count = Mod(commands[step], model.Count - start + 1);
                        builder.RemoveRange(start, count);
                        model.RemoveRange(start, count);
                        break;
                    case 8:
                        Predicate<string?> predicate = item => Values.Equals(item, value);
                        Assert.Equal(model.RemoveAll(predicate), builder.RemoveAll(predicate));
                        break;
                    case 9:
                        builder.Clear();
                        model.Clear();
                        break;
                    case 10:
                        var ancestor = history[Mod(argument, history.Count)];
                        builder = ancestor.Snapshot.ToBuilder();
                        model = ancestor.Model.ToList();
                        break;
                    case 11:
                        // Range rejection must precede enumeration and leave the buffer intact.
                        Assert.Throws<ArgumentOutOfRangeException>(() => builder.InsertRange(builder.Count + 1, ThrowingSequence<string?>()));
                        break;
                    default:
                        var appendedItems = model.Take(3).Select(ChangeValue).ToArray();
                        builder.AddRange(builder.Take(3).Select(ChangeValue));
                        model.AddRange(appendedItems);
                        break;
                }

                int expectedIndex = model.FindIndex(item => Values.Equals(item, value));
                Assert.Equal(expectedIndex, builder.IndexOf(value));
                Assert.Equal(expectedIndex >= 0, builder.Contains(value));
                var copied = new string?[model.Count + 2];
                builder.CopyTo(copied, 1);
                Assert.Null(copied[0]);
                Assert.Null(copied[copied.Length - 1]);
                Assert.Equal(model, copied.Skip(1).Take(model.Count));
                Verify();
                if (step % 4 == 0) Remember();
            }
            Remember();
            Verify();
        }
    }

    [Property(MaxTest = 100, StartSize = 1, EndSize = 48, Replay = "2026121502," + Gamma)]
    public void Sets_match_a_hash_set_model_across_bulk_edits_and_ancestor_branches(int[] commands, int[] data)
    {
        var policy = new KeyPolicy();
        foreach (ValueSetStorage storage in Enum.GetValues(typeof(ValueSetStorage)))
        {
            var builder = new ValueSetBuilder<string>(storage, policy, storage == ValueSetStorage.Sorted ? policy : null);
            var model = new HashSet<string>(policy);
            var history = new List<(IValueSet<string> Snapshot, string[] Model, string[] Contents, int Hash)>();

            void Remember()
            {
                var snapshot = builder.Build();
                history.Add((snapshot, model.ToArray(), snapshot.ToArray(), snapshot.GetHashCode()));
            }

            void Verify()
            {
                Assert.Equal(storage, builder.Storage);
                Assert.Same(policy, builder.ElementComparer);
                Assert.Same(storage == ValueSetStorage.Sorted ? policy : null, builder.OrderingComparer);
                Assert.False(builder.IsReadOnly);
                AssertSet(model, builder, builder.Count, policy);
                if (storage == ValueSetStorage.Sorted) AssertDescending(model, builder);
                foreach (var saved in history)
                {
                    Assert.Same(policy, saved.Snapshot.ElementComparer);
                    AssertSet(saved.Model, saved.Snapshot, saved.Snapshot.Count, policy);
                    Assert.Equal(saved.Contents, saved.Snapshot.ToArray());
                    if (saved.Snapshot is IValueSortedSet<string> sorted)
                    {
                        Assert.Same(policy, sorted.OrderingComparer);
                        AssertDescending(saved.Model, sorted);
                    }
                    Assert.Equal(saved.Hash, saved.Snapshot.GetHashCode());
                }
            }

            Remember();
            Verify();
            for (int step = 0; step < commands.Length; step++)
            {
                int argument = Argument(data, step);
                string key = Key(argument);
                string[] other = [key, key.ToUpperInvariant(), Key(unchecked(argument + 1))];
                switch (Mod(commands[step], 13))
                {
                    case 0: Assert.Equal(model.Add(key), builder.Add(key)); break;
                    case 1: Assert.Equal(model.Remove(key), builder.Remove(key)); break;
                    case 2: model.UnionWith(other); builder.UnionWith(other); break;
                    case 3: model.IntersectWith(other); builder.IntersectWith(other); break;
                    case 4: model.ExceptWith(other); builder.ExceptWith(other); break;
                    case 5: model.SymmetricExceptWith(other); builder.SymmetricExceptWith(other); break;
                    case 6:
                        Predicate<string> predicate = item => Selected(item, key);
                        Assert.Equal(model.RemoveWhere(predicate), builder.RemoveWhere(predicate));
                        break;
                    case 7: model.Clear(); builder.Clear(); break;
                    case 8:
                        var ancestor = history[Mod(argument, history.Count)];
                        builder = ancestor.Snapshot.ToBuilder();
                        model = new HashSet<string>(ancestor.Model, policy);
                        break;
                    case 9:
                        var union = model.Select(ToggleSuffix).ToArray();
                        builder.UnionWith(builder.Select(ToggleSuffix));
                        model.UnionWith(union);
                        break;
                    case 10:
                        var difference = model.Select(ToggleSuffix).ToArray();
                        builder.SymmetricExceptWith(builder.Select(ToggleSuffix));
                        model.SymmetricExceptWith(difference);
                        break;
                    case 11:
                        var removed = model.Where(item => Selected(item, key)).ToArray();
                        builder.ExceptWith(builder.Where(item => Selected(item, key)));
                        model.ExceptWith(removed);
                        break;
                    default:
                        var kept = model.Where(item => Selected(item, key)).ToArray();
                        builder.IntersectWith(builder.Where(item => Selected(item, key)));
                        model.IntersectWith(kept);
                        break;
                }

                Assert.Equal(model.Contains(key), builder.Contains(key));
                Assert.Equal(model.IsSubsetOf(other), builder.IsSubsetOf(other));
                Assert.Equal(model.IsProperSubsetOf(other), builder.IsProperSubsetOf(other));
                Assert.Equal(model.IsSupersetOf(other), builder.IsSupersetOf(other));
                Assert.Equal(model.IsProperSupersetOf(other), builder.IsProperSupersetOf(other));
                Assert.Equal(model.Overlaps(other), builder.Overlaps(other));
                Assert.Equal(model.SetEquals(other), builder.SetEquals(other));
                var copied = new string[model.Count + 2];
                builder.CopyTo(copied, 1);
                Assert.Null(copied[0]);
                Assert.Null(copied[copied.Length - 1]);
                AssertSet(model, copied.Skip(1).Take(model.Count), model.Count, policy);
                Verify();
                if (step % 4 == 0) Remember();
            }
            Remember();
            Verify();
        }
    }

    [Property(MaxTest = 100, StartSize = 1, EndSize = 48, Replay = "2026121503," + Gamma)]
    public void Dictionaries_match_an_independent_model_across_bulk_edits_and_ancestor_branches(int[] commands, int[] data)
    {
        var policy = new KeyPolicy();
        foreach (ValueDictionaryStorage storage in Enum.GetValues(typeof(ValueDictionaryStorage)))
        {
            bool sortedStorage = storage is ValueDictionaryStorage.Sorted or ValueDictionaryStorage.SortedArray;
            var builder = new ValueDictionaryBuilder<string, string?>(storage, policy, Values, sortedStorage ? policy : null);
            var model = new Dictionary<string, string?>(policy);
            var history = new List<(IValueDictionary<string, string?> Snapshot, Dictionary<string, string?> Model, KeyValuePair<string, string?>[] Contents,
                IEnumerable<string> Keys, IEnumerable<string?> Values, int Hash)>();

            void Remember()
            {
                var snapshot = builder.Build();
                history.Add((snapshot, new Dictionary<string, string?>(model, policy), snapshot.ToArray(), snapshot.Keys, snapshot.Values, snapshot.GetHashCode()));
            }

            void Verify()
            {
                Assert.Equal(storage, builder.Storage);
                Assert.Same(policy, builder.KeyComparer);
                Assert.Same(Values, builder.ValueComparer);
                Assert.Same(sortedStorage ? policy : null, builder.OrderingComparer);
                AssertMap(model, builder, builder.Keys, builder.Values);
                if (sortedStorage) AssertDescending(model.Keys, builder.Keys);
                foreach (var saved in history)
                {
                    Assert.Same(policy, saved.Snapshot.KeyComparer);
                    Assert.Same(Values, saved.Snapshot.ValueComparer);
                    AssertMap(saved.Model, saved.Snapshot, saved.Keys, saved.Values);
                    Assert.Equal(saved.Contents, saved.Snapshot.ToArray());
                    if (saved.Snapshot is IValueSortedDictionary<string, string?> sorted)
                    {
                        Assert.Same(policy, sorted.OrderingComparer);
                        AssertDescending(saved.Model.Keys, sorted.Keys);
                    }
                    Assert.Equal(saved.Hash, saved.Snapshot.GetHashCode());
                }
            }

            Remember();
            Verify();
            for (int step = 0; step < commands.Length; step++)
            {
                int argument = Argument(data, step);
                string key = Key(argument);
                string? value = Value(argument);
                switch (Mod(commands[step], 13))
                {
                    case 0: builder[key] = value; model[key] = value; break;
                    case 1:
                        if (model.TryGetValue(key, out var previous))
                        {
                            if (Values.Equals(previous, value)) builder.Add(key, value);
                            else Assert.Throws<ArgumentException>(() => builder.Add(key, value));
                        }
                        else { builder.Add(key, value); model.Add(key, value); }
                        break;
                    case 2:
                        bool absent = !model.ContainsKey(key);
                        Assert.Equal(absent, builder.TryAdd(key, value));
                        if (absent) model.Add(key, value);
                        break;
                    case 3: Assert.Equal(model.Remove(key), builder.Remove(key)); break;
                    case 4:
                        string? compatible = model.TryGetValue(key, out var current) ? current : value;
                        builder.AddRange([new(key, compatible), new(key.ToUpperInvariant(), AlternateCase(compatible))]);
                        if (!model.ContainsKey(key)) model.Add(key, compatible);
                        break;
                    case 5:
                        builder.SetItems([new(key, value), new(key.ToUpperInvariant(), ChangeValue(value))]);
                        model[key] = ChangeValue(value);
                        break;
                    case 6:
                        builder.RemoveRange([key, "missing", key.ToUpperInvariant()]);
                        model.Remove(key);
                        break;
                    case 7: builder.Clear(); model.Clear(); break;
                    case 8:
                        var ancestor = history[Mod(argument, history.Count)];
                        builder = ancestor.Snapshot.ToBuilder();
                        model = new Dictionary<string, string?>(ancestor.Model, policy);
                        break;
                    case 9:
                        var updated = model.Select(pair => new KeyValuePair<string, string?>(pair.Key, ChangeValue(pair.Value))).ToArray();
                        builder.SetItems(builder.Select(pair => new KeyValuePair<string, string?>(pair.Key, ChangeValue(pair.Value))));
                        foreach (var pair in updated) model[pair.Key] = pair.Value;
                        break;
                    case 10:
                        var removed = model.Keys.Where(item => Selected(item, key)).ToArray();
                        builder.RemoveRange(builder.Keys.Where(item => Selected(item, key)));
                        foreach (var item in removed) model.Remove(item);
                        break;
                    case 11:
                        builder.AddRange(builder.Select(pair => new KeyValuePair<string, string?>(pair.Key.ToUpperInvariant(), AlternateCase(pair.Value))));
                        break;
                    default:
                        Assert.Throws<ArgumentNullException>(() => builder.Add(null!, value));
                        break;
                }

                Assert.Equal(model.ContainsKey(key), builder.ContainsKey(key));
                bool found = model.TryGetValue(key, out var expected);
                Assert.Equal(found, builder.TryGetValue(key, out var actual));
                Assert.True(Values.Equals(expected, actual));
                if (!found) Assert.Throws<KeyNotFoundException>(() => builder[key]);
                Verify();
                if (step % 4 == 0) Remember();
            }
            Remember();
            Verify();
        }
    }

    [Property(MaxTest = 100, StartSize = 1, EndSize = 48, Replay = "2026121504," + Gamma)]
    public void Ordered_dictionaries_match_a_list_model_across_positional_edits_and_ancestor_branches(int[] commands, int[] data)
    {
        var policy = new KeyPolicy();
        var builder = new ValueOrderedDictionaryBuilder<string, string?>(policy, Values);
        var model = new List<KeyValuePair<string, string?>>();
        var history = new List<(ValueOrderedDictionary<string, string?> Snapshot, KeyValuePair<string, string?>[] Model,
            IEnumerable<string> Keys, IEnumerable<string?> Values, int Hash)>();

        void Remember()
        {
            var snapshot = builder.Build();
            history.Add((snapshot, model.ToArray(), snapshot.Keys, snapshot.Values, snapshot.GetHashCode()));
        }

        void Verify()
        {
            Assert.Same(policy, builder.KeyComparer);
            Assert.Same(Values, builder.ValueComparer);
            Assert.Equal(model.Count, builder.Count);
            Assert.Equal(model, builder.ToArray());
            Assert.Equal(model.Select(pair => pair.Key), builder.Keys);
            Assert.Equal(model.Select(pair => pair.Value), builder.Values);
            for (int i = 0; i < model.Count; i++)
            {
                Assert.Equal(model[i], builder.GetAt(i));
                Assert.True(builder.ContainsKey(model[i].Key.ToUpperInvariant()));
                Assert.True(builder.TryGetValue(model[i].Key, out var value));
                Assert.Equal(model[i].Value, value);
            }
            foreach (var saved in history)
            {
                Assert.Same(policy, saved.Snapshot.KeyComparer);
                Assert.Same(Values, saved.Snapshot.ValueComparer);
                Assert.Equal(saved.Model.Length, saved.Snapshot.Count);
                Assert.Equal(saved.Model, saved.Snapshot.ToArray());
                Assert.Equal(saved.Model.Select(pair => pair.Key), saved.Keys);
                Assert.Equal(saved.Model.Select(pair => pair.Value), saved.Values);
                for (int i = 0; i < saved.Model.Length; i++) Assert.Equal(saved.Model[i], saved.Snapshot.GetAt(i));
                Assert.Equal(saved.Hash, saved.Snapshot.GetHashCode());
            }
        }

        Remember();
        Verify();
        for (int step = 0; step < commands.Length; step++)
        {
            int argument = Argument(data, step);
            string key = Key(argument);
            string? value = Value(argument);
            int existing = model.FindIndex(pair => policy.Equals(pair.Key, key));
            switch (Mod(commands[step], 9))
            {
                case 0:
                    builder[key] = value;
                    if (existing < 0) model.Add(new(key, value));
                    else model[existing] = new(model[existing].Key, value);
                    break;
                case 1:
                    if (existing >= 0)
                    {
                        if (Values.Equals(model[existing].Value, value)) builder.Add(key, value);
                        else Assert.Throws<ArgumentException>(() => builder.Add(key, value));
                    }
                    else { builder.Add(key, value); model.Add(new(key, value)); }
                    break;
                case 2:
                    int position = Mod(argument, model.Count + 1);
                    if (existing >= 0) Assert.Throws<ArgumentException>(() => builder.Insert(position, key, value));
                    else { builder.Insert(position, key, value); model.Insert(position, new(key, value)); }
                    break;
                case 3:
                    Assert.Equal(existing >= 0, builder.Remove(key));
                    if (existing >= 0) model.RemoveAt(existing);
                    break;
                case 4:
                    if (model.Count == 0) Assert.Throws<ArgumentOutOfRangeException>(() => builder.RemoveAt(0));
                    else
                    {
                        int removed = Mod(argument, model.Count);
                        builder.RemoveAt(removed);
                        model.RemoveAt(removed);
                    }
                    break;
                case 5: builder.Clear(); model.Clear(); break;
                case 6:
                    var ancestor = history[Mod(argument, history.Count)];
                    builder = ancestor.Snapshot.ToBuilder();
                    model = ancestor.Model.ToList();
                    break;
                case 7:
                    Assert.Throws<ArgumentOutOfRangeException>(() => builder.Insert(builder.Count + 1, key, value));
                    break;
                default:
                    if (existing >= 0)
                    {
                        Assert.True(builder.Remove(key));
                        model.RemoveAt(existing);
                    }
                    builder.Add(key.ToUpperInvariant(), value);
                    model.Add(new(key.ToUpperInvariant(), value));
                    break;
            }

            int index = model.FindIndex(pair => policy.Equals(pair.Key, key));
            Assert.Equal(index >= 0, builder.ContainsKey(key));
            Assert.Equal(index >= 0, builder.TryGetValue(key, out var actual));
            if (index >= 0) Assert.Equal(model[index].Value, actual);
            else
            {
                Assert.Null(actual);
                Assert.Throws<KeyNotFoundException>(() => builder[key]);
            }
            Verify();
            if (step % 4 == 0) Remember();
        }
        Remember();
        Verify();
    }

    private static void AssertSet(IEnumerable<string> expected, IEnumerable<string> actual, int count, KeyPolicy policy)
    {
        var model = new HashSet<string>(expected, policy);
        var elements = actual.ToArray();
        Assert.Equal(model.Count, count);
        Assert.Equal(model.Count, elements.Length);
        Assert.True(model.SetEquals(elements));
    }

    private static void AssertMap(Dictionary<string, string?> expected, IReadOnlyDictionary<string, string?> actual,
        IEnumerable<string> keys, IEnumerable<string?> values)
    {
        Assert.Equal(expected.Count, actual.Count);
        var pairs = actual.ToArray();
        Assert.Equal(expected.Count, pairs.Length);
        Assert.Equal(pairs.Select(pair => pair.Key), keys);
        Assert.Equal(pairs.Select(pair => pair.Value), values);
        Assert.Equal(expected.Count, new HashSet<string>(pairs.Select(pair => pair.Key), expected.Comparer).Count);
        foreach (var pair in pairs)
        {
            Assert.True(expected.TryGetValue(pair.Key, out var value));
            // Standard immutable builders may retain an existing value representative when
            // its comparer considers an assignment equal; copied hash builders may replace it.
            Assert.True(Values.Equals(value, pair.Value));
            Assert.True(actual.TryGetValue(pair.Key.ToUpperInvariant(), out var found));
            Assert.True(Values.Equals(value, found));
            Assert.True(Values.Equals(value, actual[pair.Key]));
        }
    }

    private static void AssertDescending(IEnumerable<string> expected, IEnumerable<string> actual)
        => Assert.Equal(expected.Select(key => key.ToUpperInvariant()).OrderByDescending(key => key, StringComparer.Ordinal),
            actual.Select(key => key.ToUpperInvariant()));

    private static int Argument(int[] data, int step) => data.Length == 0 ? 0 : data[step % data.Length];
    private static int Mod(int value, int modulus) => (int)(((long)value % modulus + modulus) % modulus);
    private static string Key(int value) => (value < 0 ? "k" : "K") + Mod(value, 8);
    private static string? Value(int value) => Mod(value, 5) == 0 ? null : (value < 0 ? "v" : "V") + Mod(value, 7);
    private static string? AlternateCase(string? value) => value?.ToLowerInvariant();
    private static string ChangeValue(string? value) => value is null ? "present" : value + "!";
    private static string ToggleSuffix(string key) => key.EndsWith("!", StringComparison.Ordinal) ? key.Substring(0, key.Length - 1) : key + "!";
    private static bool Selected(string item, string key) => StringComparer.OrdinalIgnoreCase.Compare(item, key) <= 0;

    private static IEnumerable<T> ThrowingSequence<T>()
    {
        yield return Throw();
        static T Throw() => throw new InvalidOperationException("The rejected range must not enumerate its input.");
    }
}

public sealed class DictionaryAssignmentTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(ValueDictionaryStorage.PersistentHash)]
    [InlineData(ValueDictionaryStorage.Hash)]
    [InlineData(ValueDictionaryStorage.Frozen)]
    [InlineData(ValueDictionaryStorage.Sorted)]
    [InlineData(ValueDictionaryStorage.SortedArray)]
    public void Single_bulk_and_builder_assignments_preserve_value_semantics_and_the_original(ValueDictionaryStorage storage)
    {
        var keys = StringComparer.Ordinal;
        var values = StringComparer.OrdinalIgnoreCase;
        bool sorted = storage is ValueDictionaryStorage.Sorted or ValueDictionaryStorage.SortedArray;
        var seed = new ValueDictionaryBuilder<string, string>(storage, keys, values, sorted ? keys : null);
        seed.Add("k", "A");
        var original = seed.Build();

        foreach (string input in new[] { "a", "B" })
        {
            var single = original.SetItem("k", input);
            var batch = original.SetItems([new("k", input)]);
            var builder = original.ToBuilder();
            builder["k"] = input;
            var built = builder.Build();

            // Observe the spelling separately from the equality contract.
            output.WriteLine($"{storage} A -> {input}  SetItem={single["k"]}  SetItems={batch["k"]}  Builder={built["k"]}");
            foreach (var result in new[] { single, batch, built })
            {
                Assert.Single(result);
                Assert.Same(keys, result.KeyComparer);
                Assert.Same(values, result.ValueComparer);
                Assert.True(values.Equals(input, result["k"]));
                Assert.Equal(values.Equals("A", input), original.Equals(result));
            }
            Assert.Equal("A", original["k"]);
        }
    }
}
