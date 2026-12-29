using System.Numerics;

// Exact weighted set cover. The bit set identifies the remaining distinctions,
// not a list of defects. Each candidate costs one restart from the initial state.
internal static class Cover
{
    public static string[] Solve(int count, int prefixLength, IEnumerable<(string Word, BigInteger Mask)> candidates)
    {
        if (count == 0) return [""];
        var options = candidates.Where(c => c.Mask != 0).GroupBy(c => c.Mask)
            .Select(g => g.OrderBy(c => c.Word.Length).ThenBy(c => c.Word, StringComparer.Ordinal).First())
            .OrderBy(c => c.Word.Length).ThenBy(c => c.Word, StringComparer.Ordinal).ToArray();
        var memo = new Dictionary<BigInteger, (int Cost, string[] Words)> { [0] = (0, []) };
        return Visit((BigInteger.One << count) - 1).Words;

        (int Cost, string[] Words) Visit(BigInteger need)
        {
            if (memo.TryGetValue(need, out var cached)) return cached;
            var first = need & -need;
            (int Cost, string[] Words) best = (int.MaxValue, []);
            foreach (var (word, mask) in options)
            {
                if ((first & mask) == 0) continue;
                int cost = prefixLength + word.Length;
                var next = need & ~mask;
                // A nonempty remainder needs at least one further nonempty suffix.
                if (cost + (next == 0 ? 0 : prefixLength + 1) >= best.Cost) continue;
                var rest = Visit(next);
                if (cost + rest.Cost < best.Cost)
                    best = (cost + rest.Cost, [word, ..rest.Words]);
            }
            if (best.Cost == int.MaxValue) throw new InvalidOperationException("No common distinguishing input");
            return memo[need] = best;
        }
    }
}
