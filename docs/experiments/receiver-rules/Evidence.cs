using System.Numerics;

internal static class Evidence
{
    public static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    // Walk the exact edges again, checking all observations and loop closure.
    public static string Replay(Graph g, Failure bad, int mask)
    {
        int at = 0, loop = -1;
        var names = new List<string>();
        for (int i = 0; i < bad.Path.Length; i++)
        {
            var step = bad.Path[i];
            if (i == bad.Cycle) loop = at;
            Require(g.Nodes[at].Error == null && g.Nodes[at].Edges.Contains(step) &&
                    Search.Enabled(step, mask) && (loop < 0 || step.Reliable), "broken failure trace");
            names.Add((i == bad.Cycle ? "repeat " : "") + step.Event);
            at = step.To;
        }
        Require(bad.Cycle >= 0 ? at == loop && !g.Nodes[at].Complete : g.Nodes[at].Error == bad.Reason,
                "missing final violation");
        return $"{string.Join(" -> ", names)} [{bad.Reason}]";
    }

    // Explain an empty observation row using conflict clauses. A failure
    // requires every decision on its path. If all but one are mandatory,
    // the remaining decision is forbidden. Totality can then force a new one.
    public static string[] Explain(Graph g, Result search)
    {
        foreach (var target in g.Rows.OrderByDescending(r => r.IsQuery))
        {
            var proof = new List<string>();
            int forced = 0;
            var rejected = new Dictionary<int, Failure>();
            while (true)
            {
                foreach (var f in search.Conflicts.OrderBy(f => f.Path.Length))
                {
                    int free = f.Cells & ~forced;
                    if (BitOperations.IsPow2(free)) rejected.TryAdd(free, f);
                }
                int banned = rejected.Keys.Aggregate(0, (x, y) => x | y);
                if ((banned & target.All) == target.All) break;
                int previous = forced;
                foreach (var row in g.Rows.Where(row => row != target && (row.All & forced) == 0))
                {
                    int allowed = row.All & ~banned;
                    if (!BitOperations.IsPow2(allowed)) continue;
                    foreach (var (bit, f) in rejected.Where(kv => (kv.Key & row.All) != 0))
                        proof.Add($"  exclude {row.When} / {row.Actions(bit)} via {Replay(g, f, g.All)}");
                    proof.Add($"  forced {row.When} => {row.Actions(allowed)}");
                    forced |= allowed;
                }
                if (previous == forced) break;
            }

            var blocked = rejected.Where(kv => (target.All & kv.Key) != 0).ToArray();
            if (blocked.Sum(kv => kv.Key) != target.All) continue;
            var counts = new HashSet<int>();
            proof.Add($"  no remaining action at {target.When}");
            foreach (var (cell, f) in blocked)
            {
                Require((f.Cells & ~forced) == cell, "unproved exclusion");
                int index = Array.FindLastIndex(f.Path, e => e.Cell == cell);
                var before = g.Nodes[index == 0 ? 0 : f.Path[index - 1].To];
                counts.Add(before.Runs);
                proof.Add($"    {target.Actions(cell)} fails via {Replay(g, f, g.All)}");
                proof.Add($"      before decision {index + 1} | {before.Facts}");
            }
            if (counts.Contains(0) && counts.Contains(1)) return proof.ToArray();
        }
        // Unit propagation is only an explanation aid, never the search.
        throw new Unknown("No simple pair of histories explaining this conflict");
    }

    public static IEnumerable<int> Tables(Graph g)
    {
        for (int table = g.All; table != 0; table = (table - 1) & g.All)
            if (g.Total(table)) yield return table;
    }

    public static void Tests()
    {
        static void Stops(Action invoke)
        {
            try { invoke(); }
            catch (Unknown) { return; }
            throw new InvalidOperationException("incomplete search accepted");
        }

        var g = Receiver.Build(Cases.Print, View.Full);
        Stops(() => Receiver.Build(Cases.Print, View.Full, limit: 1));
        Stops(() => Search.Infer(g, budget: 1));
        Require(!g.Total(0) && !g.Total(g.All & ~g.Rows[0].All), "missing receiver decision accepted");
        Require(g.Nodes.All(n => n.Edges.Select(e => e.Event).Distinct().Count() == n.Edges.Length),
                "history alphabet not deterministic");
        foreach (var mask in Tables(g))
            Require(g.Nodes[0].Edges.Any(e => e.Event == "RequestLost" && Search.Enabled(e, mask)) &&
                    g.Nodes[0].Edges.Any(e => e.Event == "Delay" && Search.Enabled(e, mask)),
                    "controller suppressed the environment");

        // A reliable two-step cycle with an exit still permits starvation.
        var row = Observation.Delivery(View.Blind, false, false);
        var cycle = new Graph("loop", View.Blind, [row], [
            new("first", 0, null, false, [new(1, "a", 1, true), new(2, "done", 2, true)]),
            new("second", 0, null, false, [new(0, "b", 0, true)]),
            new("done", 1, null, true, [])]);
        var failure = Search.Check(cycle, cycle.All, out _)!;
        Require(failure.Cycle == 0 && failure.Path.Length == 2, "nontrivial loop missed");
        Replay(cycle, failure, cycle.All);
        Require(Search.Infer(cycle).Frontier.Single().Table == 2, "wrong loop cut");
        var fault = cycle with { Nodes = [new("uncontrolled", 0, null, false, [new(0, "spin", 0, true)])] };
        Require(Search.Infer(fault).Frontier.Length == 0, "uncontrollable failure ignored");
        var dead = fault with { Nodes = [new("dead", 0, null, false, [])] };
        Stops(() => Search.Infer(dead));

        var print = Rule.Infer(Cases.Print, View.QueryOnly).Single();
        Require(print.Allowed(Observation.Delivery(View.QueryOnly, true, false)).SequenceEqual([ActionId.Skip]),
                "query-only receiver should discard earlier attempts");
        Require(Rule.Infer(Cases.Print, View.Volatile).Length == 0, "lost record");
        Require(Rule.Infer(Cases.Replace, View.Blind).Length == 1, "idempotent goal");
        Require(Rule.Infer(Cases.ReplaceOnce, View.Blind).Length == 0, "execution-sensitive goal");
    }
}
