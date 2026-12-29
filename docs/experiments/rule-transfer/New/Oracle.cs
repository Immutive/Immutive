// Independent specification of the two builds. Do not use generated codes
// to group rows: a classification bug must not also change the expected range.
internal static class Oracle
{
    public static void Run(Func<int, int[], (int min, int max)> range, Func<int, int, bool, int> classify)
    {
        // All joint comparison cells, including both sides of every cut.
        int[] prices = [int.MinValue, 9_999, 10_000, 19_999, 20_000, int.MaxValue];
        int[] days = [int.MinValue, 0, 1, 2, int.MaxValue];
        var rows = new List<(int Signature, int Code, bool Old, bool New)>();
        var codes = new Dictionary<int, int>();
        foreach (int price in prices)
        foreach (int late in days)
        foreach (bool flag in new[] { false, true })
        {
            bool oldHit = price >= 10_000 && late > 0 && flag;
            bool newHit = price >= 20_000 && late > 1;
            int signature = (price >= 10_000 ? 1 : 0) | (late > 0 ? 2 : 0) | (flag ? 4 : 0);
            int code = classify(price, late, flag);
            if (codes.TryGetValue(signature, out int previous) && previous != code)
                throw new InvalidOperationException($"Inconsistent classification of ({price}, {late}, {flag})");
            codes[signature] = code;
            rows.Add((signature, code, oldHit, newHit));
        }
        if (codes.Count != 8 || codes.Values.Distinct().Count() != 8)
            throw new InvalidOperationException("The eight independent old signatures must be distinct.");

        int inputs = 0, positive = 0, negative = 0;
        int[] checkedGroups = new int[3];
        for (int n = 0; n <= 3; n++)
        {
            var groups = new Dictionary<(int Kind, int Head, int Tail), (int Min, int Max, int[] Sample)>();
            var sample = new int[n];

            void Record(int kind, int head, int tail, int count)
            {
                var key = (kind, head, tail);
                if (!groups.TryGetValue(key, out var g))
                    groups.Add(key, (count, count, (int[])sample.Clone()));
                else if (count < g.Min || count > g.Max)
                    groups[key] = (Math.Min(g.Min, count), Math.Max(g.Max, count), g.Sample);
            }

            void Visit(int i, int oldHits, int newHits, int firstPage, int secondPage)
            {
                if (i == n)
                {
                    inputs++;
                    Record(0, oldHits, 0, newHits);
                    Record(1, firstPage + secondPage, 0, newHits);
                    Record(2, firstPage, secondPage, newHits);
                    return;
                }
                foreach (var row in rows)
                {
                    sample[i] = row.Code;
                    // Two bits per bucket suffice for at most three rows.
                    int unit = 1 << (2 * row.Signature);
                    Visit(i + 1, oldHits + (row.Old ? 1 : 0), newHits + (row.New ? 1 : 0),
                        firstPage + (i < 2 ? unit : 0), secondPage + (i < 2 ? 0 : unit));
                }
            }

            Visit(0, 0, 0, 0, 0);
            foreach (var (key, expected) in groups)
            {
                var actual = range(key.Kind, expected.Sample);
                if (actual != (expected.Min, expected.Max))
                    throw new InvalidOperationException($"n={n}, group={key}, expected " +
                        $"[{expected.Min},{expected.Max}], got [{actual.min},{actual.max}]");
                checkedGroups[key.Kind]++;
                if (n > 0 && expected.Max == 0) negative++;
                if (expected.Max > 0) positive++;
            }
        }
        if (inputs != 219_661 || !checkedGroups.SequenceEqual([10, 165, 333]) || positive == 0 || negative == 0)
            throw new InvalidOperationException("Incomplete coverage of the old observations.");
        Console.WriteLine($"Oracle: {inputs} ordered inputs, {checkedGroups.Sum()} exact ranges " +
            $"(count {checkedGroups[0]}, joint {checkedGroups[1]}, pages {checkedGroups[2]}).");
    }
}
