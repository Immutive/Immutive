internal static class ReadOrder
{
    // For independent, uniformly distributed counts with equal page costs,
    // the chance to stop next at target t, total width W and page width w
    // is max(0,1-t/(w+1)) + max(0,1-(W-t+1)/(w+1)), increasing with w.
    // An adjacent swap only affects the cost of reading the second page.
    // Thus descending width minimizes expected reads. Inductively even after
    // observing a page, the rest can be sorted independently of its outcome.
    public static int[] WidestFirst((int min, int max)[] bounds)
    {
        foreach (var (min, max) in bounds)
            if (min < 0 || max < min) throw new ArgumentOutOfRangeException(nameof(bounds));
        return Enumerable.Range(0, bounds.Length).Where(i => bounds[i].min != bounds[i].max)
            .OrderByDescending(i => bounds[i].max - bounds[i].min).ToArray();
    }

    // Subtract all minima. An unresolved target t satisfies 1 <= t <= total width.
    // After picking any width w with R > 0 left, an adversary can reveal
    // x = max(0, t - R) in [0,w], leaving 1 <= t - x <= R. Thus every order,
    // even adaptive, needs all uncertain pages in the worst case. This requires
    // independent pages and every integer in each interval to be achievable.
    public static void Check()
    {
        int cases = 0, wideWins = 0, sourceWins = 0, ties = 0;
        for (int n = 0; n <= 4; n++)
        for (int code = 0; code < 1 << (2 * n); code++)
        {
            var widths = Enumerable.Range(0, n).Select(i => (code >> (2 * i)) & 3).ToArray();
            var bounds = widths.Select((w, i) => (min: i, max: i + w)).ToArray();
            int[] source = Enumerable.Range(0, n).Where(i => widths[i] > 0).ToArray();
            int[] wide = WidestFirst(bounds);
            if (!wide.SequenceEqual(source.OrderBy(i => -widths[i]).ThenBy(i => i)))
                throw new InvalidOperationException("Unexpected page order");

            // Minimize worst cost and uniform total separately. The latter is
            // exact expected cost times the number of possible count vectors.
            var memo = new Dictionary<(int, int), (int Worst, int Sum)>();
            (int Worst, int Sum) Optimal(int mask, int t, int remaining)
            {
                if (t <= 0 || t > remaining) return (0, 0);
                if (memo.TryGetValue((mask, t), out var best)) return best;
                int worlds = 1;
                foreach (int i in source)
                    if ((mask & (1 << i)) != 0) worlds *= widths[i] + 1;
                best = (int.MaxValue, int.MaxValue);
                foreach (int i in source)
                {
                    int bit = 1 << i;
                    if ((mask & bit) == 0) continue;
                    int worst = 0, sum = worlds;
                    for (int x = 0; x <= widths[i]; x++)
                    {
                        var child = Optimal(mask ^ bit, t - x, remaining - widths[i]);
                        worst = Math.Max(worst, 1 + child.Worst);
                        sum += child.Sum;
                    }
                    best = (Math.Min(best.Worst, worst), Math.Min(best.Sum, sum));
                }
                return memo[(mask, t)] = best;
            }

            int total = widths.Sum();
            var actual = new int[n];
            for (int target = 0; target <= total + 1; target++)
            {
                int worstWide = 0, worstSource = 0, sumWide = 0;
                void Enumerate(int p)
                {
                    if (p < n)
                    {
                        for (int x = 0; x <= widths[p]; x++) { actual[p] = x; Enumerate(p + 1); }
                        return;
                    }
                    int a = Reads(source, widths, actual, target), b = Reads(wide, widths, actual, target);
                    worstSource = Math.Max(worstSource, a);
                    worstWide = Math.Max(worstWide, b);
                    sumWide += b;
                    if (a < b) sourceWins++;
                    else if (b < a) wideWins++;
                    else ties++;
                }
                Enumerate(0);
                var optimal = Optimal((1 << n) - 1, target, total);
                int expected = target > 0 && target <= total ? source.Length : 0;
                if (optimal.Worst != expected || worstWide != expected || worstSource != expected)
                    throw new InvalidOperationException("Page minimax mismatch");
                if (sumWide != optimal.Sum) throw new InvalidOperationException("Uniform expected cost mismatch");
                cases++;
            }
        }
        // For widths (1,2), threshold 1, counts (1,0) favor source order,
        // while (0,1) favor widest first. Neither dominates pointwise.
        if (sourceWins == 0 || wideWins == 0) throw new InvalidOperationException("Missing tradeoff");
        // Even with independent pages, give the narrow page a 3/4 chance
        // of one hit and the wide page a uniform count. All six worlds remain.
        int narrowCost = 0, wideCost = 0;
        for (int x = 0; x <= 1; x++)
        for (int y = 0; y <= 2; y++)
        {
            int weight = x == 0 ? 1 : 3;
            narrowCost += weight * Reads([0, 1], [1, 2], [x, y], 1);
            wideCost += weight * Reads([1, 0], [1, 2], [x, y], 1);
        }
        if (narrowCost != 15 || wideCost != 16) throw new InvalidOperationException("Nonuniform cost mismatch");
        Console.WriteLine($"Minimax: {cases} cases, both orders tie adaptive. Uniform mean: widest ties adaptive. " +
            $"Fewer reads per input: source={sourceWins}, widest={wideWins}, tied={ties}. " +
            $"Nonuniform mean: source={narrowCost}/12, widest={wideCost}/12.");
    }

    private static int Reads(int[] order, int[] widths, int[] actual, int target)
    {
        int remaining = widths.Sum(), reads = 0;
        foreach (int i in order)
        {
            if (target <= 0 || target > remaining) break;
            target -= actual[i];
            remaining -= widths[i];
            reads++;
        }
        return reads;
    }
}
