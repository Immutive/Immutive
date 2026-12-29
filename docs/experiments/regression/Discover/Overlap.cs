using System.Numerics;

internal static class Overlap
{
    // #343's row is now a possible four-step test. The two predicates of
    // interest are detection of cancellation and detection of contention.
    public static void Check(Corpus corpus)
    {
        var rows = corpus.Words.Where(c => c.Cost == 4).GroupBy(c => c.Mask)
            .OrderBy(g => g.Key).Select(g => g.First()).ToArray();
        int[] signatures = rows.Select(c => c.Mask | ((c.Mask & 3) == 3 ? 32 : 0)).ToArray();
        var basis = new Basis(signatures, [0, 1, 2, 3, 4]);
        if (basis.Derive(5) != null) throw new InvalidOperationException("Overlap unexpectedly fixed");
        var (left, right) = basis.Witness(5);

        // Add the same test on both sides to cover the remaining defects.
        var rest = rows.Single(c => c.Mask == 28);
        Candidate<Input[]>[] Pool(BigInteger[] weights) => weights.SelectMany((n, i) =>
            Enumerable.Repeat(rows[i], (int)n)).Append(rest).ToArray();
        var a = Pool(left);
        var b = Pool(right);
        static int[] Counts(Candidate<Input[]>[] tests) => Enumerable.Range(0, 5)
            .Select(i => tests.Count(t => (t.Mask & (1 << i)) != 0)).ToArray();
        var x = Cover.Minimum(5, a);
        var y = Cover.Minimum(5, b);
        if (a.Length != b.Length || !Counts(a).SequenceEqual(Counts(b)) || x.Cost == y.Cost)
            throw new InvalidOperationException("Bad witness");
        Console.WriteLine($"equal counts={string.Join(',', Counts(a))}");
        foreach (var pool in new[] { a, b })
        {
            var suite = Cover.Minimum(5, pool);
            Console.WriteLine($"pool={string.Join(" / ", pool.Select(t => Study.Path(t.Test)))} " +
                $"steps={suite.Cost} cases={suite.Cases.Length}");
        }
    }
}
