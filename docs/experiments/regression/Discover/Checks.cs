internal static class Checks
{
    public static void Run(Corpus known)
    {
        var best = CrossCheck(known);
        Require(best.Cost == 5 && best.Cases.Length == 2 && known.Words.Length == 4776 &&
            known.OneSided == 507, "primary result");
        for (int i = 0; i < known.Faults.Length; i++)
            Console.WriteLine($"first {known.Faults[i]}: {Study.Path(known.Shortest[i])}");
        var fromShortest = Cover.Minimum(known.Faults.Length,
            known.Words.Where(c => known.Shortest.Any(w => w.SequenceEqual(c.Test))));
        Require(known.Shortest.Sum(w => w.Length) == 8 &&
            fromShortest is { Cost: 6, Cases.Length: 3 }, "shortest witnesses alone");
        Console.WriteLine("first witnesses=8 steps / 5 cases, best subset=6 / 3, all candidates=5 / 2");

        // Same number of detected defects does not imply the same coverage.
        int cancel = Mask(known, Input.CancelAck);
        int race = Mask(known, Input.RaceWrite);
        Require(cancel == 17 && race == 18, "two defects each, only one in common");
        Overlap.Check(known);
        Require(!Emit.Detects(best, Lane.RetryWhilePending), "unknown fault counted");
        var unsupported = new Candidate<Input[]>(31, 1, [Input.CancelParked]);
        var blocked = new Suite<Input[]>(6, [unsupported, ..best.Cases]);
        Require(!Emit.Detects(blocked, Lane.IgnoreCancel), "unavailable prefix counted");
        var hidden = Corpus.Build(Corpus.Known, trace: false);
        Require(Missing(hidden) == 16, "omitting requests should miss DoubleRead");
        var noLookup = Corpus.Build(Corpus.Known, inputs: Study.Inputs.Where(x => x != Input.Lookup).ToArray());
        Require(Missing(noLookup) == 12, "omitting lookup should miss ticket and draft faults");
        Console.WriteLine("no events: uncovered DoubleRead, no Lookup: uncovered ForgetTicket and UseDraft");

        var shared = Comparison.Compare(Study.Record(Lane.SharedSync), Study.Record(Lane.SharedAsync));
        Require(shared.Difference == null && shared.Finding == Finding.PartialDomain, "shared fault");
        Console.WriteLine("shared defect: no difference on common domain");
        var more = Corpus.Build(Corpus.Extended);
        Require(best.Cases.All(c => (Mask(more, c.Test) & 32) == 0), "held-out defect should survive");
        var improved = CrossCheck(more);
        Console.WriteLine($"held-out first: {Study.Path(more.Shortest[^1])}");
        foreach (var c in improved.Cases) Console.WriteLine($"extended: {Study.Path(c.Test)} mask={c.Mask}");
        VerifySolver();
        Console.WriteLine("PASS");
    }

    static Suite<Input[]> CrossCheck(Corpus corpus)
    {
        var selected = corpus.Select();
        var oracle = Exhaustive.Check(corpus.Faults, corpus.Words.ToDictionary(w => Study.Path(w.Test), w => w.Mask));
        Require(oracle == (selected.Cost, selected.Cases.Length), "minimum disagrees");
        Require(selected.Cost == selected.Cases.Sum(c => c.Test.Length) &&
            selected.Cases.Aggregate(0, (mask, c) => mask | c.Mask) == (1 << corpus.Faults.Length) - 1, "coverage");
        return selected;
    }

    static int Mask(Corpus corpus, params Input[] word) =>
        corpus.Words.Single(w => w.Test.SequenceEqual(word)).Mask;

    static int Missing(Corpus corpus)
    {
        try { corpus.Select(); }
        catch (MissingCoverage e) { return e.Missing; }
        throw new InvalidOperationException("unexpected complete cover");
    }

    static void VerifySolver()
    {
        // Independent small set systems. Exhaust all subsets without any grouping.
        var rng = new Random(345);
        for (int trial = 0; trial < 256; trial++)
        {
            int size = 1 << rng.Next(1, 6);
            var items = Enumerable.Range(0, rng.Next(1, 10))
                .Select(i => new Candidate<int>(rng.Next(size), rng.Next(1, 6), i)).ToArray();
            var brute = (int.MaxValue, int.MaxValue);
            for (int subset = 0; subset < 1 << items.Length; subset++)
            {
                int covered = 0, cost = 0, count = 0;
                for (int i = 0; i < items.Length; i++)
                {
                    if ((subset & (1 << i)) == 0) continue;
                    covered |= items[i].Mask;
                    cost += items[i].Cost;
                    count++;
                }
                if (covered == size - 1 && (cost, count).CompareTo(brute) < 0) brute = (cost, count);
            }
            try
            {
                var plan = Cover.Minimum(System.Numerics.BitOperations.Log2((uint)size), items);
                Require((plan.Cost, plan.Cases.Length) == brute, $"solver {trial}");
            }
            catch (MissingCoverage) when (brute.Item1 == int.MaxValue) { }
        }
        Console.WriteLine("independent small coverage problems=256");
    }

    static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }
}
