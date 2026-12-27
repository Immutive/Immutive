using Bucket = Immutive.ValueCollections.ValueDictionary<int, int>;

namespace Immutive.ValueCollections.Benchmarks;

// A closed int experiment. No inspection of the persistent dictionary's private nodes.
internal static class DictionaryDiffModel
{
    internal readonly record struct Edit(int Key, int? Value);

    internal readonly record struct Change(
        int Key, int? Before, int? After, int? ReplacementKey = null, bool RepresentativeOnly = false);

    internal static Bucket[] Build(KeyValuePair<int, int>[] items, int width,
        IEqualityComparer<int>? keys = null, IEqualityComparer<int>? values = null)
    {
        keys ??= EqualityComparer<int>.Default;
        if (width == 1) return [new Bucket(items, keys, values)];
        var builders = Enumerable.Range(0, width)
            .Select(_ => new ValueDictionaryBuilder<int, int>(keyComparer: keys, valueComparer: values)).ToArray();
        foreach (var pair in items)
            builders[Slot(keys, pair.Key, width)].Add(pair.Key, pair.Value);
        return builders.Select(b => (Bucket)b.Build()).ToArray();
    }

    private static int Slot(IEqualityComparer<int> keys, int key, int width)
        => (int)((uint)keys.GetHashCode(key) % (uint)width);

    // Group writes in one native builder per touched partition. Keep the other roots.
    internal static Bucket[] Update(Bucket[] source, Edit[] edits)
    {
        if (edits.Length == 0) return source;
        var writers = new ValueDictionaryBuilder<int, int>?[source.Length];
        foreach (var (key, value) in edits)
        {
            int slot = Slot(source[0].KeyComparer, key, source.Length);
            var writer = writers[slot] ??= new ValueDictionaryBuilder<int, int>(source[slot]);
            if (value.HasValue) writer[key] = value.Value;
            else writer.Remove(key);
        }
        var next = source.ToArray();
        for (int i = 0; i < writers.Length; i++)
            if (writers[i] is { } writer) next[i] = (Bucket)writer.Build();
        return next;
    }

    internal static (Change[] Changes, int Visits) Diff(Bucket[] before, Bucket[] after, bool skipShared = true)
    {
        if (ReferenceEquals(before, after)) return ([], 0);
        if (before.Length != after.Length) throw new ArgumentException("Different partition counts.");
        int visits = 0;
        var changes = new List<Change>();
        for (int i = 0; i < before.Length; i++)
        {
            var left = before[i];
            var right = after[i];
            if (skipShared && ReferenceEquals(left, right)) continue;
            if (!ReferenceEquals(left.KeyComparer, right.KeyComparer)
                || !ReferenceEquals(left.ValueComparer, right.ValueComparer))
                throw new ArgumentException("Different comparison policies.");

            // Look up the actual stored key, even if the comparer equates e.g. +1 and -1.
            // Index once during the additions pass. Repeated linear TryGetKey would be quadratic.
            HashSet<int>? representatives = ReferenceEquals(left.KeyComparer, EqualityComparer<int>.Default)
                ? null : new(right.KeyComparer);
            foreach (var pair in right)
            {
                visits++;
                representatives?.Add(pair.Key);
                if (!left.ContainsKey(pair.Key)) changes.Add(new(pair.Key, null, pair.Value));
            }
            foreach (var pair in left)
            {
                visits++;
                if (!right.TryGetValue(pair.Key, out var value))
                {
                    changes.Add(new(pair.Key, pair.Value, null));
                    continue;
                }
                int key = pair.Key;
                if (representatives != null && !representatives.TryGetValue(pair.Key, out key))
                    throw new InvalidOperationException("Inconsistent key comparer.");
                if (pair.Value != value || key != pair.Key)
                    changes.Add(new(pair.Key, pair.Value, value, key == pair.Key ? null : key,
                        left.ValueComparer.Equals(pair.Value, value)));
            }
        }
        return (changes.OrderBy(c => c.Key).ToArray(), visits);
    }
}
