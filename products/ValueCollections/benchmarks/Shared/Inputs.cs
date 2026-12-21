namespace Immutive.ValueCollections.Benchmarks;

public static class Inputs
{
    public const int Seed = 42;
    public const int ProbeCount = 64;
    public const int EditCount = 16;

    // Multiplication by an odd number is a permutation of the 32-bit integers.
    public static int Key(int index) => unchecked(index * 16777619);

    public static int[] Items(int count)
    {
        var items = Enumerable.Range(0, count).Select(Key).ToArray();
        var random = new Random(Seed);
        for (int i = items.Length - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
        return items;
    }

    public static KeyValuePair<int, int>[] Pairs(int count) =>
        Items(count).Select((key, index) => new KeyValuePair<int, int>(key, index + 1)).ToArray();

    public static int[] Probes(int[] items) => Enumerable.Range(0, ProbeCount)
        .Select(i => (i & 1) == 0 ? items[(i * 97) % items.Length] : Key(items.Length + i))
        .ToArray();

    public static int SumLookups(IReadOnlyDictionary<int, int> map, int[] probes)
    {
        int sum = 0;
        foreach (int key in probes)
            if (map.TryGetValue(key, out int value)) sum = unchecked(sum + value);
        return sum;
    }

    public static int CountHits(IReadOnlySet<int> set, int[] probes)
    {
        int count = 0;
        foreach (int key in probes)
            if (set.Contains(key)) count++;
        return count;
    }

    public static bool DictionaryEqual(IReadOnlyDictionary<int, int> left, IReadOnlyDictionary<int, int> right)
    {
        if (left.Count != right.Count) return false;
        foreach (var (key, value) in left)
            if (!right.TryGetValue(key, out int other) || value != other) return false;
        return true;
    }
}
