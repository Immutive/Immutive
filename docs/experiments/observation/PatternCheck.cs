internal static class PatternCheck
{
    private static void Require(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Incorrect answers for a future predicate.");
    }

    public static void Run()
    {
        // A string oracle independent of the sliding mask and the update algorithm.
        static bool[] Bits(string s) => s.Select(c => c == '1').ToArray();
        static int[] Codes(string s) => Enumerable.Range(0, Math.Max(0, s.Length - 3))
            .Select(i => Convert.ToInt32(s.Substring(i, 4), 2)).ToArray();
        static int Expected(string s) => Codes(s).Aggregate(0, (mask, p) => mask | (1 << p));
        var samples = new[] { "", "010", "1111", "10001", "111011101110", "0000100110101111000" }
            .Select(s => (Seen: Seen4.Read(Row.Build(Bits(s))), Words: Codes(s))).ToArray();
        for (int mask = 0; mask <= ushort.MaxValue; mask++)
        {
            var q = Question4.Where(w => (mask & (1 << ((w[0] ? 8 : 0) + (w[1] ? 4 : 0) +
                (w[2] ? 2 : 0) + (w[3] ? 1 : 0)))) != 0);
            Require(q.Accepts == mask);
            foreach (var (seen, words) in samples)
                Require(seen.Any(q) == words.Any(p => (mask & (1 << p)) != 0));
        }
        int edits = 0;
        for (int code = 1; code < 2048; code++)
        {
            var s = Convert.ToString(code, 2)[1..];
            var row = new Tracked4(Row.Build(Bits(s)));
            int old = Expected(s);
            Require(row.Seen.Bits == old);
            for (int i = 0; i < s.Length; i++)
            {
                var next = row.Set(i, s[i] == '0');
                string t = s[..i] + (s[i] == '0' ? "1" : "0") + s[(i + 1)..];
                Require(next.Seen.Bits == Expected(t) && row.Seen.Bits == old);
                Require(next.Set(i, s[i] == '1').Seen.Bits == old);
                edits++;
            }
        }

        // Even a mask plus the seven input bits around the edit is insufficient.
        var a = new Tracked4(Row.Build(Bits("000010000")));
        var b = new Tracked4(Row.Build(Bits("000010001")));
        var fourZeros = Question4.Where(w => !w.Contains(true));
        Require(a.Seen == b.Seen && a.Seen.Any(fourZeros));
        Require(a.Set(3, true).Seen.Any(fourZeros) && !b.Set(3, true).Seen.Any(fourZeros));

        var data = new bool[10_000];
        var original = new Tracked4(Row.Build(data));
        var branch = original;
        var random = new Random(338);
        foreach (int i in new[] { 4094, 4095, 4096, 4097 }.Concat(Enumerable.Range(0, 250).Select(_ => random.Next(data.Length))))
        {
            data[i] = !data[i];
            branch = branch.Set(i, data[i]);
            Require(branch.Seen == Seen4.Read(Row.Build(data)) && original.Seen.Bits == 1);
        }
        Console.WriteLine($"All 65536 questions on {samples.Length} rows, {edits} flips and inverses, 254 chained positions.");
    }
}
