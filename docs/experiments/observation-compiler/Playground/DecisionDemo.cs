using System.Text.Json;
using static Checks;

internal static class DecisionDemo
{
    // Row code = amount band + 3*late + 6*flag. The UI only adds up
    // the generated contributions and looks up the verified count tables.
    private sealed record Trace(int[][] Contributions, Dictionary<int, int[][]> Data);

    public static void Write(string file)
    {
        var bills = Build(DecisionCases.Facts, BillsIndex.Joint, Bills.Joint,
            i => new Bill(new[] { 5_000, 20_000, 120_000 }[i % 3], i / 3 % 2, false, i >= 6));
        var machines = Build([MachinesIndex.Hot, MachinesIndex.Pressure, MachinesIndex.Online, MachinesIndex.Critical],
            MachinesIndex.Stop, Machines.Stop,
            i => new Machine(new[] { 45, 90, 110 }[i % 3], i / 3 % 2 == 1 ? 15 : 10, i >= 6));
        string data = JsonSerializer.Serialize(bills);
        Require(data == JsonSerializer.Serialize(machines));
        var template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "DecisionDemo.html"));
        using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
        using var writer = new StreamWriter(stream);
        writer.Write(template.Replace("__OBSERVATIONS__", data));
        Console.WriteLine($"Interactive: {bills.Data.Count} summaries, 2 domains, 20736 x 16 observations each.");
    }

    private static Trace Build<T>(Condition<T>[] facts, Condition<T> target, Func<T, bool> direct, Func<int, T> make)
    {
        var schema = target.Owner;
        var contributions = Enumerable.Range(0, 12).Select(i =>
        {
            int bits = schema.Classify(make(i));
            return facts.Select(f => (bits >> f.Id) & 1).Append(direct(make(i)) ? 1 : 0).ToArray();
        }).ToArray();
        var data = new Dictionary<int, int[][]>();
        var ids = facts.Select(f => f.Id).ToArray();
        int Key(int n, int[] counts) => 625 * n + counts[0] + 5 * counts[1] + 25 * counts[2] + 125 * counts[3];
        for (int n = 0; n <= 4; n++)
        {
            var planner = new Evidence(schema.Signatures, ids, target.Id, n, 1);
            var general = new Evidence(schema.Signatures, ids, target.Id, n, 1, allowBox: false);
            for (int u = 0; u <= n; u++)
                for (int a = u; a <= n; a++)
                    for (int b = u; b <= n; b++)
                        for (int c = u; c <= n; c++)
                        {
                            int[] counts = [a, b, c, u];
                            var proof = planner.Explain(counts);
                            var expected = general.Explain(counts);
                            Require(proof.Min == expected.Min && proof.Max == expected.Max &&
                                proof.Reasons.SequenceEqual(expected.Reasons) && proof.Changes.SequenceEqual(expected.Changes));
                            data.Add(Key(n, counts), [[proof.Min, proof.Max], proof.Reasons, proof.Changes]);
                        }
        }

        // Cross-check every UI state against all actual placements. Independently
        // group the placements by untouched counts and fixed observed hits.
        var actual = new Dictionary<(int Key, int Hits), (int Lo, int Hi)>();
        int[] rest = new int[4];
        for (int code = 0; code < 12 * 12 * 12 * 12; code++)
            for (int seen = 0; seen < 16; seen++)
            {
                int raw = code, hits = 0, total = 0;
                Array.Clear(rest);
                for (int i = 0; i < 4; i++)
                {
                    var row = contributions[raw % 12];
                    raw /= 12;
                    total += row[4];
                    if ((seen & (1 << i)) != 0) hits += row[4];
                    else for (int j = 0; j < 4; j++) rest[j] += row[j];
                }
                var key = (Key(4 - int.PopCount(seen), rest), hits);
                actual[key] = actual.TryGetValue(key, out var x) ?
                    (Math.Min(total, x.Lo), Math.Max(total, x.Hi)) : (total, total);
            }
        foreach (var ((key, hits), (lo, hi)) in actual)
        {
            var range = data[key][0];
            Require(range[0] + hits == lo && range[1] + hits == hi);
        }
        return new(contributions, data);
    }
}
