using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Immutive.ValueCollections;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var loaded = typeof(ValueSortedDictionary<,>).Assembly.Location;
if (Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(loaded))) != args[1])
    throw new InvalidOperationException("DLL mismatch");
Console.Error.WriteLine($"runtime={Environment.Version} cpu={Environment.ProcessorCount}");
#if SMALL_INT
new Cases<int>(args[0] == "bcl", 16, i => i, Comparer<int>.Default).Run();
#else
foreach (int n in new[] { 16, 4096 })
{
    new Cases<int>(args[0] == "bcl", n, i => i, Comparer<int>.Default).Run();
    new Cases<string>(args[0] == "bcl", n, i => i.ToString("X4"), StringComparer.Ordinal).Run();
}
#endif

sealed class Cases<K>(bool standard, int n, Func<int, K> key, IComparer<K> order) where K : notnull
{
#if SMALL_INT
    const int Queries = 65536 * 16;
#else
    const int Queries = 65536;
#endif
    int Builds => 32768 / n;
    int Batches => Math.Min(4096, 262144 / n);
    delegate bool Lookup(K key, out int value);
    static object? sink;

    static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Result differs from reference");
    }

    void Report(string op, int count, long start, long bytes, double? live = null)
    {
        double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / count;
        double alloc = (GC.GetAllocatedBytesForCurrentThread() - bytes) / (double)count;
        Console.WriteLine($"{typeof(K).Name},{n},{op},{count},{ns:F4},{alloc:F4},{live:F4}");
    }

    // Hold distinct results while sharing the input keys and the original snapshot.
    static double Retained(Func<int, object> make, int copies)
    {
        var held = new object[copies];
        long before = GC.GetTotalMemory(true);
        for (int i = 0; i < held.Length; i++) held[i] = make(i);
        long after = GC.GetTotalMemory(true);
        GC.KeepAlive(held);
        GC.KeepAlive(make);
        return (after - before) / (double)copies;
    }

    void Create<R>(string op, int count, Func<int, R> make, Action<R, int> verify) where R : class
    {
#if SMALL_INT
        count *= 16;
#endif
        foreach (int i in new[] { 0, n / 2, n - 1 }) verify(make(i), i);
        for (int i = 0; i < Math.Max(2, count / 16); i++) sink = make(i);
        sink = null;
        int copies = op.StartsWith("SetItem.", StringComparison.Ordinal) ? 1024 : Math.Min(512, 32768 / n);
        double live = Retained(make, copies);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++) sink = make(i);
        Report(op, count, start, bytes, live);
        GC.KeepAlive(sink);
        sink = null;
    }

    void Read(string name, Lookup find, K[] hits, K[] misses, int[] permutation)
    {
        foreach (bool hit in new[] { true, false })
        {
            K[] probes = hit ? hits : misses;
            for (int i = 0; i < n; i++)
            {
                Require(find(probes[i], out int value) == hit);
                Require(value == (hit ? permutation[i] + 1 : 0));
            }
            long expected = hit ? (long)Queries * (n + 1) / 2 : -Queries;
            long sum = 0;
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < Queries; i++)
                sum += find(probes[i & (n - 1)], out int value) ? value : -1;
            long end = Stopwatch.GetTimestamp();
            long used = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Require(sum == expected);
            double ns = Stopwatch.GetElapsedTime(start, end).TotalNanoseconds / Queries;
            string suffix = hit ? "hit" : "miss";
            Console.WriteLine($"{typeof(K).Name},{n},{name}.{suffix},{Queries},{ns:F4},{used / (double)Queries:F4},");
        }
    }

    public void Run()
    {
        int[] indices = Enumerable.Range(0, n).ToArray();
        new Random(578).Shuffle(indices);
        K[] keys = indices.Select(i => key(2 * i)).ToArray();
        K[] hits = indices.Select(i => key(2 * i)).ToArray();
        K[] misses = indices.Select(i => key(2 * i + 1)).ToArray();
        var pairs = indices.Select((i, j) => KeyValuePair.Create(keys[j], i + 1)).ToArray();
        var sorted = pairs.OrderBy(p => p.Key, order).ToArray();
        var native = ImmutableSortedDictionary.CreateBuilder<K, int>(order);
        foreach (var p in pairs) native.Add(p.Key, p.Value);
        var original = native.ToImmutable();
        var product = new ValueSortedDictionary<K, int>(pairs);
        Require(typeof(K) != typeof(string) || !ReferenceEquals(hits[0], keys[0]));

        Read("Sorted", standard ? original.TryGetValue : product.TryGetValue, hits, misses, indices);
        var persistent = ImmutableDictionary.CreateBuilder<K, int>();
        foreach (var p in pairs) persistent.Add(p.Key, p.Value);
        var hash = new Dictionary<K, int>(pairs);
        foreach (var storage in Enum.GetValues<ValueDictionaryStorage>())
        {
            Lookup lookup = !standard ? new ValueDictionaryBuilder<K, int>(pairs, storage).TryGetValue
                : storage switch
                {
                    ValueDictionaryStorage.PersistentHash => persistent.TryGetValue,
                    ValueDictionaryStorage.Hash or ValueDictionaryStorage.Frozen => hash.TryGetValue,
                    ValueDictionaryStorage.Sorted or ValueDictionaryStorage.SortedArray => native.TryGetValue,
                    _ => throw new InvalidOperationException()
                };
            Read("Builder." + storage, lookup, hits, misses, indices);
        }

        Create<IReadOnlyDictionary<K, int>>("Sorted.new", Builds, _ =>
        {
            if (!standard) return new ValueSortedDictionary<K, int>(pairs);
            var b = ImmutableSortedDictionary.CreateBuilder<K, int>(order);
            foreach (var p in pairs) b.Add(p.Key, p.Value);
            return b.ToImmutable();
        }, (map, _) => Require(map.SequenceEqual(sorted)));

        foreach (bool existing in new[] { true, false })
        {
            var probes = existing ? hits : misses;
            Create<IReadOnlyDictionary<K, int>>(existing ? "SetItem.edit" : "SetItem.grow", 8192, i =>
            {
                var k = probes[i & (n - 1)];
                return standard ? original.SetItem(k, -1) : product.SetItem(k, -1);
            }, (map, i) =>
            {
                var expected = new SortedDictionary<K, int>(hash, order) { [probes[i]] = -1 };
                Require(map.SequenceEqual(expected));
            });
        }
        Require(original.SequenceEqual(sorted) && product.SequenceEqual(sorted));

        var array = new ValueDictionaryBuilder<K, int>(pairs, ValueDictionaryStorage.SortedArray);
        Create<IReadOnlyDictionary<K, int>>("SortedArray.Build", Builds, _ =>
        {
            if (!standard) return array.Build();
            var result = new SortedList<K, int>(native.Count, order);
            foreach (var p in native) result.Add(p.Key, p.Value);
            return result;
        }, (map, _) => Require(map.SequenceEqual(sorted)));

        Sets(keys, hits, sorted.Select(p => p.Key).ToArray());
        Bulk(pairs, hits, misses, hash);
    }

    void Sets(K[] keys, K[] hits, K[] sorted)
    {
        foreach (var input in new[] { keys, keys.Concat(hits).ToArray() })
        {
            Create<IEnumerable<K>>(input.Length == n ? "Set.new" : "Set.twice", Builds, _ =>
            {
                if (!standard) return new ValueSortedSet<K>(input);
                var b = ImmutableSortedSet.CreateBuilder<K>(order);
                foreach (var k in input) b.Add(k);
                return b.ToImmutable();
            }, (result, _) => Require(result.SequenceEqual(sorted)));
        }
        Create<IEnumerable<K>>("SetBuilder.fill", Builds, _ =>
        {
            if (standard)
            {
                var b = ImmutableSortedSet.CreateBuilder<K>(order);
                foreach (var k in keys) b.Add(k);
                return b;
            }
            var product = new ValueSetBuilder<K>(ValueSetStorage.Sorted);
            foreach (var k in keys) product.Add(k);
            return product;
        }, (result, _) => Require(result.SequenceEqual(sorted)));

        var native = ImmutableSortedSet.CreateBuilder<K>(order);
        foreach (var k in keys) native.Add(k);
        var target = new ValueSetBuilder<K>(keys, ValueSetStorage.Sorted);
        Func<K, bool> add = standard ? native.Add : target.Add;
        foreach (var k in hits) Require(!add(k));
        int added = 0;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < Queries; i++)
            if (add(hits[i & (n - 1)])) added++;
        Report("SetBuilder.duplicate", Queries, start, bytes);
        Require(added == 0 && native.SequenceEqual(sorted) && target.SequenceEqual(sorted));
    }

    void Bulk(KeyValuePair<K, int>[] pairs, K[] hits, K[] misses, Dictionary<K, int> hash)
    {
        var source = new ValueHashDictionary<K, int>(pairs);
        foreach (bool add in new[] { true, false })
        foreach (int growth in n == 16 ? new[] { 0, 16 } : new[] { 0, 16, n })
        {
            var input = growth > 0
                ? misses.Take(growth).Select((k, i) => KeyValuePair.Create(k, -i - 1)).ToArray()
                : hits.Take(16).Select((k, i) => KeyValuePair.Create(k, add ? pairs[i].Value : -i - 1)).ToArray();
            var expected = new Dictionary<K, int>(hash);
            foreach (var p in input) expected[p.Key] = p.Value;
            string name = (add ? "AddRange" : "SetItems") + (growth == 0 ? ".existing" : ".grow" + growth);
            Create<IReadOnlyDictionary<K, int>>(name, growth > 16 ? Builds : Batches, _ =>
            {
                if (!standard) return add ? source.AddRange(input) : source.SetItems(input);
                var copy = new Dictionary<K, int>(hash);
                foreach (var p in input)
                {
                    if (!add) copy[p.Key] = p.Value;
                    else if (!copy.TryAdd(p.Key, p.Value) && copy[p.Key] != p.Value)
                        throw new ArgumentException();
                }
                return copy;
            }, (result, _) =>
            {
                Require(result.Count == expected.Count && expected.All(p => result[p.Key] == p.Value));
                if (result is IValueDictionary<K, int> snapshot)
                    Require(ReferenceEquals(source.KeyComparer, snapshot.KeyComparer)
                        && ReferenceEquals(source.ValueComparer, snapshot.ValueComparer));
            });
            Require(source.Count == n && hash.Count == n &&
                pairs.All(p => source[p.Key] == p.Value && hash[p.Key] == p.Value));
        }
    }
}
