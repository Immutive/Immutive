using static Checks;

internal static class EvidenceChecks
{
    public static void Run()
    {
        int sequences = 0, decisions = 0, replays = 0, unknown = 0, ties = 0, longer = 0;
        Verify(BillsIndex.Joint, Bills.Joint,
            (BillsIndex.Flag, Bills.Flag), (BillsIndex.Large, Bills.Large), (BillsIndex.Late, Bills.Late));
        Verify(BillsIndex.Joint, Bills.Joint,
            (BillsIndex.Large, Bills.Large), (BillsIndex.Late, Bills.Late), (BillsIndex.Flag, Bills.Flag),
            (BillsIndex.Urgent, Bills.Urgent), (BillsIndex.Duplicate, Bills.Duplicate), (BillsIndex.Small, Bills.Small));
        Verify(MachinesIndex.Stop, Machines.Stop,
            (MachinesIndex.Hot, Machines.Hot), (MachinesIndex.Pressure, Machines.Pressure),
            (MachinesIndex.Online, Machines.Online), (MachinesIndex.Critical, Machines.Critical));
        Verify(MachinesIndex.Alarm, Machines.Alarm,
            (MachinesIndex.Cool, Machines.Cool), (MachinesIndex.Offline, Machines.Offline),
            (MachinesIndex.Pressure, Machines.Pressure), (MachinesIndex.Online, Machines.Online));
        Require(ties > 0 && longer > 0 && unknown > 0);
        Console.WriteLine($"Evidence: {sequences} ordered inputs across 4 queries, {decisions} decisions " +
            $"({unknown} ambiguous, {ties} tied shortest, {longer} longer alternatives), {replays} endpoint replays.");

        void Verify<T>(Condition<T> target, Func<T, bool> match,
            params (Condition<T> Fact, Func<T, bool> Read)[] facts)
        {
            var domain = target.Owner;
            int[] ids = facts.Select(f => f.Fact.Id).ToArray();
            int[] subsets = Enumerable.Range(0, 1 << facts.Length).ToArray();
            for (int n = 0; n <= 4; n++)
            {
                var rows = new T[n];
                var observed = new Dictionary<string, (int[] Counts, HashSet<int> Hits)>();
                // Use the original predicates on each ordered input. Do not assume
                // that every integer between two achievable target counts is possible.
                void Visit(int index)
                {
                    if (index < n)
                    {
                        foreach (var row in domain.Examples) { rows[index] = row; Visit(index + 1); }
                        return;
                    }
                    sequences++;
                    int[] counts = facts.Select(f => rows.Count(f.Read)).ToArray();
                    string key = string.Join(",", counts);
                    if (!observed.TryGetValue(key, out var entry)) observed[key] = entry = (counts, []);
                    entry.Hits.Add(rows.Count(match));
                }
                Visit(0);
                var plans = Enumerable.Range(0, n + 2)
                    .Select(k => new Evidence(domain.Signatures, ids, target.Id, n, k)).ToArray();
                foreach (var (counts, hits) in observed.Values)
                {
                    int Changed(int[] other)
                    {
                        int mask = 0;
                        for (int i = 0; i < counts.Length; i++)
                            if (other[i] != counts[i]) mask |= 1 << i;
                        return mask;
                    }
                    var worlds = observed.Values.SelectMany(x => x.Hits.Select(h => (Diff: Changed(x.Counts), Hits: h))).ToArray();
                    var bounds = new (int Min, int Max)[subsets.Length];
                    foreach (int known in subsets)
                    {
                        var possible = worlds.Where(w => (w.Diff & known) == 0).Select(w => w.Hits);
                        (int Min, int Max) range = (possible.Min(), possible.Max());
                        bounds[known] = range;
                        // Extreme witnesses depend on the projection, not the threshold.
                        foreach (bool high in new[] { false, true })
                        {
                            var example = plans[1].Example(counts, known, high).Select(i => domain.Examples[i]).ToArray();
                            Require(example.Length == n && example.Count(match) == (high ? range.Max : range.Min));
                            Require((Changed(facts.Select(f => example.Count(f.Read)).ToArray()) & known) == 0);
                            replays++;
                        }
                    }
                    for (int k = 0; k < plans.Length; k++)
                    {
                        var p = plans[k].Explain(counts);
                        bool? yes = hits.All(h => h >= k) ? true : hits.All(h => h < k) ? false : null;
                        Require(p.Min == hits.Min() && p.Max == hits.Max() && p.Yes == yes);
                        decisions++;
                        if (yes == null)
                        {
                            Require(p.Reasons.Length == 0 && p.Changes.Length == 0);
                            unknown++;
                            continue;
                        }
                        var reasons = Minimal(subsets.Where(s => yes.Value ? bounds[s].Min >= k : bounds[s].Max < k));
                        // Directly compare each possible contrary world with this state.
                        var changes = Minimal(worlds.Where(w => (w.Hits >= k) != yes.Value).Select(w => w.Diff));
                        Require(reasons.SequenceEqual(p.Reasons.Order()) && changes.SequenceEqual(p.Changes.Order()));
                        int shortest = reasons.Min(int.PopCount);
                        if (reasons.Count(r => int.PopCount(r) == shortest) > 1) ties++;
                        if (reasons.Any(r => int.PopCount(r) > shortest)) longer++;
                    }
                }
            }
        }
    }

    private static int[] Minimal(IEnumerable<int> masks)
    {
        int[] set = masks.Distinct().ToArray();
        return set.Where(x => !set.Any(y => y != x && (x & y) == y)).Order().ToArray();
    }
}
