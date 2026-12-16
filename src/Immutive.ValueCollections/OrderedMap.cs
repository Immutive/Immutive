using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Immutive.ValueCollections;

// The list owns insertion order. Both stores have the same count, and every
// positions[entries[i].Key] is i. Updates retain the existing representative key.
// Lookup is expected O(1), GetAt is O(1), and insertion/removal shifts are
// expected O(n). A snapshot exclusively owns its instance; builders copy it.
internal sealed class OrderedMap<TKey, TValue> : IReadOnlyCollection<KeyValuePair<TKey, TValue>> where TKey : notnull
{
    private readonly List<KeyValuePair<TKey, TValue>> entries;
    private readonly Dictionary<TKey, int> positions;
    private int version;

    internal OrderedMap(IEqualityComparer<TKey>? comparer = null, int capacity = 0)
    {
        entries = new List<KeyValuePair<TKey, TValue>>(capacity);
        positions = new Dictionary<TKey, int>(capacity, comparer);
    }

    private OrderedMap(OrderedMap<TKey, TValue> source)
    {
        entries = new List<KeyValuePair<TKey, TValue>>(source.entries);
        positions = new Dictionary<TKey, int>(source.positions, source.positions.Comparer);
    }

    internal OrderedMap<TKey, TValue> Copy() => new(this);

    internal OrderedMap(IEnumerable<KeyValuePair<TKey, TValue>> source, IEqualityComparer<TKey> comparer)
        : this(comparer, GetInitialCapacity(source))
    {
        foreach (var pair in source) Add(pair.Key, pair.Value);
    }

    // The portable map exposes Count through IReadOnlyCollection, which
    // modern LINQ's TryGetNonEnumeratedCount does not recognize. Unknown-count
    // inputs start empty; discovering capacity must never enumerate the source.
    internal static int GetInitialCapacity(IEnumerable<KeyValuePair<TKey, TValue>> source)
        => source is IReadOnlyCollection<KeyValuePair<TKey, TValue>> collection
            ? collection.Count
            : CollectionCompatibility.TryGetCount(source, out int count) ? count : 0;

    public int Count => entries.Count;
    internal IEnumerable<TKey> Keys { get { foreach (var pair in this) yield return pair.Key; } }
    internal IEnumerable<TValue> Values { get { foreach (var pair in this) yield return pair.Value; } }

    internal TValue this[TKey key]
    {
        get => entries[positions[key]].Value;
        set
        {
            if (positions.TryGetValue(key, out int index))
            {
                // Updating an equivalent key retains the existing representative.
                entries[index] = new KeyValuePair<TKey, TValue>(entries[index].Key, value);
                version++;
            }
            else Add(key, value);
        }
    }

    internal KeyValuePair<TKey, TValue> GetAt(int index) => entries[index];
    internal bool ContainsKey(TKey key) => positions.ContainsKey(key);

    internal bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        if (positions.TryGetValue(key, out int index))
        {
            value = entries[index].Value;
            return true;
        }
        value = default;
        return false;
    }

    internal void Add(TKey key, TValue value)
    {
        positions.Add(key, entries.Count);
        entries.Add(new KeyValuePair<TKey, TValue>(key, value));
        version++;
    }

    internal void Insert(int index, TKey key, TValue value)
    {
        Guard.NotNegative(index, nameof(index));
        Guard.NotGreaterThan(index, Count, nameof(index));
        positions.Add(key, index);
        entries.Insert(index, new KeyValuePair<TKey, TValue>(key, value));
        Reindex(index + 1);
        version++;
    }

    internal bool Remove(TKey key)
    {
        if (!positions.TryGetValue(key, out int index)) return false;
        RemoveAt(index);
        return true;
    }

    internal void RemoveAt(int index)
    {
        var pair = entries[index];
        positions.Remove(pair.Key);
        entries.RemoveAt(index);
        Reindex(index);
        version++;
    }

    private void Reindex(int start)
    {
        for (int index = start; index < entries.Count; index++)
            positions[entries[index].Key] = index;
    }

    internal void Clear()
    {
        entries.Clear();
        positions.Clear();
        version++;
    }

    public Enumerator GetEnumerator() => new(this);
    IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<KeyValuePair<TKey, TValue>>.GetEnumerator() => GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal struct Enumerator : IEnumerator<KeyValuePair<TKey, TValue>>
    {
        private readonly OrderedMap<TKey, TValue>? owner;
        private readonly int version;
        private int index;
        private KeyValuePair<TKey, TValue> current;

        internal Enumerator(OrderedMap<TKey, TValue> owner)
        {
            this.owner = owner;
            version = owner.version;
            index = 0;
            current = default;
        }

        public KeyValuePair<TKey, TValue> Current => current;
        internal object CurrentObject => index == 0 || owner is null || index > owner.Count
            ? throw new InvalidOperationException("Enumeration has not started or has already finished.")
            : current;
        object IEnumerator.Current => CurrentObject;

        public bool MoveNext()
        {
            CheckVersion();
            if (owner is not null && index < owner.Count)
            {
                current = owner.entries[index++];
                return true;
            }
            index = (owner?.Count ?? 0) + 1;
            current = default;
            return false;
        }

        public void Reset()
        {
            CheckVersion();
            index = 0;
            current = default;
        }

        public void Dispose() { }

        private void CheckVersion()
        {
            if (owner is not null && version != owner.version)
                throw new InvalidOperationException("The collection changed during enumeration.");
        }
    }
}
