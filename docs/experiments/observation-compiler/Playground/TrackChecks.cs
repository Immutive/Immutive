using static Checks;

internal static class TrackChecks
{
    public static void Run()
    {
        int inputs = 0, checks = 0, narrowed = 0;
        Verify(BillsIndex.Joint, Bills.Joint, 1,
            (BillsIndex.Large, Bills.Large), (BillsIndex.Late, Bills.Late), (BillsIndex.Flag, Bills.Flag));
        Verify(MachinesIndex.Stop, Machines.Stop, 2,
            (MachinesIndex.Pressure, Machines.Pressure), (MachinesIndex.Online, Machines.Online),
            (MachinesIndex.Hot, Machines.Hot));
        Verify(MachinesIndex.Alarm, Machines.Alarm, 1,
            (MachinesIndex.Hot, Machines.Hot), (MachinesIndex.Pressure, Machines.Pressure),
            (MachinesIndex.Online, Machines.Online), (MachinesIndex.Critical, Machines.Critical));
        Require(narrowed > 0);
        Console.WriteLine($"Tracking: {inputs} ordered inputs across 3 queries, {checks} states, {narrowed} tighter ranges.");

        void Verify<T>(Condition<T> target, Func<T, bool> match, int k,
            params (Condition<T> Fact, Func<T, bool> Read)[] observations)
        {
            var types = target.Owner.Examples;
            var facts = observations.Select(x => x.Fact).ToArray();
            var plan = new Plan<T>(target.Owner, facts, []);
            var q = plan.Observe(target, atLeast: k, length: 4, facts: facts);
            int[] Counts(T[] rows) => observations.Select(x => rows.Count(x.Read)).ToArray();
            var worlds = (from a in types
                          from b in types
                          from c in types
                          from d in types
                          let rows = new[] { a, b, c, d }
                          select (Rows: rows, Counts: Counts(rows), Hits: rows.Count(match))).ToArray();
            inputs += worlds.Length;
            // Sample edit histories. For every state, exhaust ALL ordered inputs
            // agreeing with its totals and with the rows actually seen.
            for (int i = 0; i < worlds.Length; i += 257)
            {
                var rows = worlds[i].Rows;
                var w = q.Track(plan.Capture(rows));
                T[] updated = [rows[0], types[i % types.Length], rows[2], rows[3]];
                var b = w.Set(1, updated[1]);
                var c = b.Inspect(3);
                foreach (var (state, expected, mask) in new[]
                {
                    (w, rows, 0), (w.Set(1, rows[1]), rows, 2), (b, updated, 2), (c, updated, 10),
                    (c.Inspect(3).Inspect(1), updated, 10), (c.Set(1, rows[1]), rows, 10),
                    (c.Inspect(0).Inspect(2), updated, 15), (w.Inspect(2), rows, 4), (w, rows, 0)
                })
                {
                    bool Same(T[] data, int fixedRows)
                    {
                        for (int j = 0; j < 4; j++)
                            if ((fixedRows & (1 << j)) != 0 && !EqualityComparer<T>.Default.Equals(data[j], expected[j]))
                                return false;
                        return true;
                    }
                    var counts = Counts(expected);
                    var totals = worlds.Where(x => x.Counts.AsSpan().SequenceEqual(counts)).ToArray();
                    var possible = totals.Where(x => Same(x.Rows, mask)).Select(x => x.Hits).ToArray();
                    int lo = possible.Min(), hi = possible.Max();
                    bool? yes = lo >= k ? true : hi < k ? false : null;
                    Require(state.Seen == int.PopCount(mask) && state.Yes == yes && state.Min == lo && state.Max == hi);
                    Require(Same(Enumerable.Range(0, 4).Select(j => state.Current[j]).ToArray(), 15));
                    if (totals.Any(x => x.Hits < lo || x.Hits > hi)) narrowed++;
                    checks++;
                }
            }
        }
    }
}
