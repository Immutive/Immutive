using System.Collections;
using System.Collections.Immutable;
using Xunit;

namespace Immutive.ValueCollections.Tests;

public sealed class OrderedStorageRegressionTests
{
    private sealed class CollisionComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Equals(x, y);
        public int GetHashCode(string value) => 1;
    }

    [Theory]
    [InlineData(47)]
    [InlineData(8127)]
    public void Builder_order_index_and_representatives_follow_a_list_model_with_hash_collisions(int seed)
    {
        var comparer = new CollisionComparer();
        var builder = new ValueOrderedDictionaryBuilder<string, int>(comparer);
        var model = new List<KeyValuePair<string, int>>();
        var snapshots = new List<(ValueOrderedDictionary<string, int> Value, KeyValuePair<string, int>[] Items)>();
        var random = new Random(seed);
        for (int step = 0; step < 180; step++)
        {
            string key = "k" + random.Next(16);
            string alternate = key.ToUpperInvariant();
            int existing = model.FindIndex(pair => comparer.Equals(pair.Key, key));
            switch (random.Next(5))
            {
                case 0:
                    int index = random.Next(model.Count + 1);
                    if (existing >= 0)
                        Assert.Throws<ArgumentException>(() => builder.Insert(index, alternate, step));
                    else
                    {
                        model.Insert(index, new(key, step));
                        builder.Insert(index, key, step);
                    }
                    break;
                case 1:
                    if (existing >= 0) model[existing] = new(model[existing].Key, step);
                    else model.Add(new(alternate, step));
                    builder[alternate] = step;
                    break;
                case 2:
                    Assert.Equal(existing >= 0, builder.Remove(alternate));
                    if (existing >= 0) model.RemoveAt(existing);
                    break;
                case 3 when model.Count > 0:
                    int removed = random.Next(model.Count);
                    model.RemoveAt(removed);
                    builder.RemoveAt(removed);
                    break;
                default:
                    if (existing >= 0)
                    {
                        builder.Add(alternate, model[existing].Value);
                        Assert.Throws<ArgumentException>(() => builder.Add(alternate, -1));
                    }
                    else
                    {
                        builder.Add(key, step);
                        model.Add(new(key, step));
                    }
                    break;
            }
            Assert.Equal(model, builder.ToArray());
            Assert.Equal(model.Select(pair => pair.Key), builder.Keys);
            Assert.Equal(model.Select(pair => pair.Value), builder.Values);
            for (int i = 0; i < model.Count; i++)
            {
                Assert.Same(model[i].Key, builder.GetAt(i).Key);
                Assert.True(builder.ContainsKey(model[i].Key.ToUpperInvariant()));
                Assert.True(builder.TryGetValue(model[i].Key.ToUpperInvariant(), out int value));
                Assert.Equal(model[i].Value, value);
            }
            if (step % 18 == 0) snapshots.Add((builder.Build(), model.ToArray()));
        }

        builder.Clear();
        Assert.Empty(builder.Keys);
        Assert.Empty(builder.Values);
        foreach (var snapshot in snapshots)
        {
            Assert.Equal(snapshot.Items, snapshot.Value.ToArray());
            foreach (var pair in snapshot.Items)
            {
                Assert.Equal(pair.Value, snapshot.Value[pair.Key.ToUpperInvariant()]);
                Assert.True(((IImmutableDictionary<string, int>)snapshot.Value).TryGetKey(pair.Key.ToUpperInvariant(), out var stored));
                Assert.Same(pair.Key, stored);
            }
        }
    }

    [Fact]
    public void Public_struct_enumerators_are_independent_and_builder_edits_do_not_change_a_snapshot()
    {
        var builder = new ValueOrderedDictionaryBuilder<string, int>([new("a", 1), new("b", 2), new("c", 3)]);
        ValueOrderedDictionaryBuilder<string, int>.Enumerator first = builder.GetEnumerator();
        Assert.True(first.MoveNext());
        var copy = first;
        var snapshot = builder.Build();
        Assert.True(first.MoveNext());
        Assert.Equal("b", first.Current.Key);
        Assert.Equal("a", copy.Current.Key);
        Assert.True(copy.MoveNext());
        Assert.Equal("b", copy.Current.Key);

        ValueOrderedDictionary<string, int>.Enumerator stable = snapshot.GetEnumerator();
        builder["b"] = 20;
        Assert.Throws<InvalidOperationException>(() => first.MoveNext());
        Assert.Throws<InvalidOperationException>(() => copy.MoveNext());
        builder.RemoveAt(0);
        builder.Clear();
        var observed = new List<KeyValuePair<string, int>>();
        while (stable.MoveNext()) observed.Add(stable.Current);
        Assert.Equal(new[] { new KeyValuePair<string, int>("a", 1), new("b", 2), new("c", 3) }, observed);
        first.Dispose();
        copy.Dispose();
        stable.Dispose();

        IEnumerator nongeneric = ((IEnumerable)snapshot).GetEnumerator();
        Assert.True(nongeneric.MoveNext());
        Assert.Equal(snapshot.GetAt(0), nongeneric.Current);
        (nongeneric as IDisposable)?.Dispose();
    }

    [Fact]
    public void Rejected_insertions_leave_order_lookup_and_existing_snapshot_unchanged()
    {
        string original = new('A', 1);
        var builder = new ValueOrderedDictionaryBuilder<string, int>([new(original, 1), new("b", 2)], StringComparer.OrdinalIgnoreCase);
        var before = builder.Build();
        var negativeIndex = Assert.Throws<ArgumentOutOfRangeException>("index", () => builder.Insert(-1, "c", 3));
        Assert.Equal(-1, negativeIndex.ActualValue);
        int invalidIndex = builder.Count + 1;
        var pastEnd = Assert.Throws<ArgumentOutOfRangeException>("index", () => builder.Insert(invalidIndex, "c", 3));
        Assert.Equal(invalidIndex, pastEnd.ActualValue);
        Assert.Throws<ArgumentNullException>(() => builder.Insert(0, null!, 3));
        Assert.Throws<ArgumentException>(() => builder.Insert(1, "a", 99));
        Assert.Equal(before.ToArray(), builder.ToArray());
        Assert.Same(original, builder.GetAt(0).Key);
        Assert.Equal(1, builder["a"]);
        Assert.Equal(2, builder["B"]);
        Assert.False(builder.ContainsKey("c"));
        Assert.Equal(before, builder.Build());
    }
}
