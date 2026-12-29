using static Checks;
using static BillsIndex;

internal static class EditDistanceChecks
{
    public static void Run()
    {
        // Minimum Hamming distance over explicit pairs of ordered inputs,
        // independent from the interval argument used by Observation.
        Verify(Joint, Bills.Joint, (Large, Bills.Large), (Late, Bills.Late),
            (Flag, Bills.Flag), (Urgent, Bills.Urgent));
        Verify(MachinesIndex.Alarm, Machines.Alarm, (MachinesIndex.Hot, Machines.Hot),
            (MachinesIndex.Pressure, Machines.Pressure), (MachinesIndex.Online, Machines.Online));

        var limits = new Plan<Order>(OrdersIndex.Rules, [OrdersIndex.Large], []);
        var any = limits.Capture([default(Order), default(Order)]);
        foreach (var c in new[] { OrdersIndex.Always, OrdersIndex.Impossible })
        {
            var invariant = any.Observe(c, 1).Explain(any.Detach());
            Require(invariant.MinEditsToFlip == null && invariant.HoldsAfter(long.MaxValue));
        }
        var empty = limits.Capture([]);
        Require(empty.Observe(OrdersIndex.Both, 1).Explain(empty.Detach()).MinEditsToFlip == null);

        // Four marginal counts, with 100,000 disjoint misses of each of the first three.
        const int n = 1_000_000, k = 500_000;
        var data = new Bill[n];
        var match = new Bill(20_000, 1, false, true);
        Array.Fill(data, match);
        Array.Fill(data, match with { Yen = 5000 }, 0, 100_000);
        Array.Fill(data, match with { DaysLate = 0 }, 100_000, 100_000);
        Array.Fill(data, match with { Review = false }, 200_000, 100_000);
        var plan = new Plan<Bill>(Rules, DecisionCases.Facts, []);
        var rows = plan.Capture(data);
        var proof = rows.Observe(Joint, k).Explain(rows.Detach());
        Require(proof.Min == 700_000 && proof.Max == 900_000 && proof.MinEditsToFlip == 200_001);
        Require(proof.HoldsAfter(125_000 + 75_000) && !proof.HoldsAfter(125_000 + 75_001));
        try { proof.HoldsAfter(-1); throw new InvalidOperationException("Negative edit bound accepted."); }
        catch (ArgumentOutOfRangeException) { }
        Array.Fill(data, default(Bill), 300_000, 200_000);
        Require(data.Count(Bills.Joint) == k);
        data[500_000] = default;
        Require(data.Count(Bills.Joint) == k - 1);
        data[500_000] = match with { Yen = 30_000 };
        Require(data.Count(Bills.Joint) == k); // same number of edits, opposite outcome
        Console.WriteLine("N=1000000: [700000,900000] >= 500000. Safe through 200000 edits. " +
            "At 200001 edits reached both 499999 and 500000.");
    }

    private static void Verify<T>(Condition<T> target, Func<T, bool> predicate,
        params (Condition<T> Fact, Func<T, bool> Read)[] facts)
    {
        var domain = target.Owner.Examples;
        var worlds = (from a in domain
                      from b in domain
                      from c in domain
                      let rows = new[] { a, b, c }
                      select (Rows: rows, Hits: rows.Count(predicate),
                          Counts: string.Join(",", facts.Select(x => rows.Count(x.Read))))).ToArray();
        var plan = new Plan<T>(target.Owner, facts.Select(x => x.Fact).ToArray(), []);
        int checks = 0;
        for (int k = 0; k <= 4; k++)
        {
            var question = plan.Observe(target, k, 3, facts.Select(x => x.Fact).ToArray());
            foreach (var group in worlds.GroupBy(w => w.Counts))
            {
                var source = plan.Capture(group.First().Rows);
                var proof = question.Explain(source.Detach());
                bool yes = group.First().Hits >= k;
                var alternatives = worlds.Where(w => (w.Hits >= k) != yes).ToArray();
                int? best = null;
                foreach (var x in group)
                    foreach (var y in alternatives)
                    {
                        int edits = 0;
                        for (int i = 0; i < 3; i++)
                            if (!EqualityComparer<T>.Default.Equals(x.Rows[i], y.Rows[i])) edits++;
                        best = Math.Min(best ?? 4, edits);
                    }
                Require(best == proof.MinEditsToFlip && (proof.Yes == null) == (best == 0));
                for (int edits = 0; edits <= 3; edits++)
                    Require(proof.HoldsAfter(edits) == (best == null || edits < best));
                checks++;
            }
        }
        Console.WriteLine($"{typeof(T).Name}: {checks} edit boundaries verified using {worlds.Length} ordered inputs.");
    }
}
