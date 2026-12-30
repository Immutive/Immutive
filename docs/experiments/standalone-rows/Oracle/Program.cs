using System.Collections.Immutable;
using Immutive.StructuralView.Editing;

// Compare first and subsequent results to a scan with no assumptions about ordering or density.
var random = new Random(513);
int probes = 0, skips = 0;
for (int n = 0; n < 5000; n++)
{
    int size = n % 100 == 0 ? 8192 : random.Next(16, 257);
    int step = random.Next(-100, 101);
    int origin = (n % 3) switch { 0 => int.MinValue, 1 => int.MaxValue, _ => random.Next(-1000, 1001) };
    int[] keys = Enumerable.Range(0, size).Select(i => unchecked(origin + i * step)).ToArray();
    switch (n % 5)
    {
        case 0: keys[1] = keys[^1]; break;
        case 1: random.Shuffle(keys); break;
        case 2: keys[size / 2] = unchecked(keys[size / 2] - 1); break;
        case 3: for (int i = 0; i < size; i++) keys[i] = random.Next(-size, size); break;
    }
    var rows = keys.ToImmutableArray();
    var index = new OriginalKeyIndex<int>(rows, x => x, int.MaxValue / 2, out int? first);
    if (first != Scan(keys, int.MaxValue / 2)) throw new Exception("First lookup");
    foreach (int key in keys.Take(8).Concat(keys.TakeLast(8))
        .Concat(new[] { int.MinValue, int.MaxValue, -1, 0, 1, unchecked(keys[^1] + 1), unchecked(keys[0] - 1) }))
    {
        int? expected = Scan(keys, key);
        probes++;
        int? actual;
        try
        {
            if (!index.TryLookup(key, out actual)) { skips++; continue; }
        }
        catch (InvalidOperationException) { actual = -1; }
        if (expected != actual) throw new Exception($"Unexpected match for sample {n}, key {key}");
    }
}
Console.WriteLine($"seed 513, 5000 tables, {probes} lookups, {skips} ordinary fallbacks");

static int? Scan(int[] keys, int key)
{
    int? result = null;
    for (int i = 0; i < keys.Length; i++)
    {
        if (keys[i] != key) continue;
        if (result.HasValue) return -1;
        result = i;
    }
    return result;
}
