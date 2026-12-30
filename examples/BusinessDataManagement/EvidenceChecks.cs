namespace BusinessDataManagement;

internal static class EvidenceChecks
{
    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException("Evidence: " + reason);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Expected invalid evidence to be rejected.");
    }

    internal static void Run()
    {
        Check(Evidence.Infer(0, _ => true).Minimal.SequenceEqual([0]), "unconditional");
        Check(Evidence.Infer(0, _ => false).Minimal.Count == 0, "impossible");
        var choices = Evidence.Best(new[] { 5, 4, 3, 2 }, [3, 9],
            (n, mask) => (n % 2 == 0 && (mask & 1) != 0) || (n == 3 && (mask & 2) != 0));
        Check(choices.SequenceEqual([(4, 3), (3, 9)]), "best witness per permission");
        var either = Evidence.Infer(2, x => x != 0);
        var both = Evidence.Infer(2, x => x == 3);
        Check(!either.Relevant(2, 1, 0) && both.Relevant(2, 1, 0), "OR vs AND after yes");
        Check(either.Relevant(2, 0, 1) && !both.Relevant(2, 0, 1), "OR vs AND after no");
        int calls = 0;
        var all = Evidence.Infer(8, x => { calls++; return x == 255; });
        Check(calls == 256 && all.Relevant(128, 127, 0) && !all.Sufficient(127), "no invented approval");
        Reject(() => Evidence.Infer(-1, _ => true));
        Reject(() => Evidence.Infer(9, _ => true));
        Reject(() => either.Sufficient(4));
        Reject(() => either.Relevant(0, 0, 0));
        Reject(() => either.Relevant(3, 0, 0));
        Reject(() => either.Relevant(1, 2, 2));
        Reject(() => either.Relevant(1, 0, -1));

        // Independent oracle: compare every pair of assignments, then enumerate
        // all compatible completions and explicitly discard dominated residuals.
        int[] masks = [0, 1, 2, 3, 4, 5, 6, 7];
        int monotone = 0, cases = 0;
        for (int table = 0; table < 256; table++)
        {
            bool Allows(int x) => (table & (1 << x)) != 0;
            if (masks.Any(a => Allows(a) && masks.Any(b => (a & b) == a && !Allows(b))))
            {
                Reject(() => Evidence.Infer(3, Allows));
                continue;
            }
            monotone++;
            var result = Evidence.Infer(3, Allows);
            foreach (int yes in masks)
            foreach (int denied in masks)
            {
                if ((yes & denied) != 0) continue;
                int[] possible = [.. masks.Where(x => (x & yes) == yes && (x & denied) == 0 && Allows(x))
                    .Select(x => x & ~yes)];
                int[] least = [.. possible.Where(x => !possible.Any(y => y != x && (y & x) == y))];
                if ((yes | denied) == 0) Check(result.Minimal.SequenceEqual(least), "minimal proofs");
                Check(result.Sufficient(yes) == least.Contains(0), "sufficiency");
                foreach (int bit in new[] { 1, 2, 4 })
                    Check(result.Relevant(bit, yes, denied) == least.Any(x => (x & bit) != 0), "relevance");
                cases++;
            }
        }
        Check(monotone == 20 && cases == 540, "oracle coverage");
        Console.WriteLine($"PASS evidence: {monotone}/256 monotone tables, {cases} observation states, OR/AND and bounds");
    }
}
