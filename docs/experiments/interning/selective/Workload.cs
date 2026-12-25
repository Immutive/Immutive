using System.Buffers.Binary;

namespace Selective;

internal sealed record Workload(string Name, int Size, Workload.Row[] Input)
{
    internal readonly record struct Row(int Id, byte[] Payload);

    internal static IEnumerable<Workload> Cases()
    {
        // Independent arrays, even for repeats. Roughly cap bytes per case.
        foreach ((int size, int n) in new[] { (64, 12800), (256, 10000), (1024, 6400),
                     (4096, 3200), (16384, 800), (65536, 400) })
        foreach (int rate in new[] { 0, 10, 25, 50, 90, 99 })
            yield return new("shuffle", size, Make(size, n, rate));

        foreach (int size in new[] { 64, 256, 1024, 4096, 16384 })
        foreach (int rate in new[] { 10, 25, 50, 90 })
            yield return new("fixed", size, Make(size, 400, rate));

        foreach (string order in new[] { "pairs", "cycle", "hot", "rise", "fall" })
            yield return new(order, 4096, Make(4096, 3200, 50, order));
        // Different edits outside all three sampled words, same length and metadata.
        yield return new("sparse", 4096, Make(4096, 400, 50, "sparse"));
        foreach (bool reverse in new[] { false, true })
        {
            var rows = new List<Row>();
            foreach ((int size, int n, int rate) in new[] { (64, 12800, 0), (256, 6400, 10),
                (1024, 3200, 25), (4096, 1600, 90), (16384, 400, 90), (65536, 100, 90) })
                rows.AddRange(Make(size, n, reverse ? 90 - rate : rate, start: rows.Count));
            Row[] input = rows.ToArray();
            new Random(701).Shuffle(input);
            yield return new(reverse ? "large-rare" : "large-hot", 0, input);
        }
    }

    private static Row[] Make(int size, int n, int rate, string order = "shuffle", int start = 0)
    {
        int unique = n * (100 - rate) / 100;
        int[] ids = new int[n];
        for (int i = 0; i < n; i++)
            ids[i] = start + (order switch
            {
                "pairs" => i / 2,
                "rise" => i < unique ? i : 0,
                "fall" => i <= unique ? 0 : i - unique,
                "hot" => i < unique ? i : 0,
                _ => i % unique
            });
        var random = new Random(12345 + size + rate);
        if (order is "shuffle" or "hot" or "sparse") random.Shuffle(ids);
        var templates = new byte[unique][];
        for (int i = 0; i < unique; i++)
        {
            byte[] b = templates[i] = new byte[size];
            if (order != "sparse") random.NextBytes(b);
            // Unique by construction, checked independently of the cache.
            BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(size - 16), start + i);
        }
        return ids.Select(id => new Row(id, (byte[])templates[id - start].Clone())).ToArray();
    }
}
