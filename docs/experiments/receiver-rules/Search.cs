// Every admitted receiver action is a possible choice, even if the same
// observation recurs. A contract must work for every resolution of those choices.
internal sealed record Failure(string Reason, Edge[] Path, int Cycle = -1)
{
    public int Cells => Path.Aggregate(0, (m, edge) => m | edge.Cell);
}

internal sealed record Solution(int Table, int Live);
internal sealed record Result(Solution[] Maxima, Solution[] Frontier, Failure[] Conflicts, int Examined)
{
    public bool Covers(int table) => Maxima.Any(m => (m.Table & table) == table);
}

internal static class Search
{
    public static bool Enabled(Edge e, int table) => e.Cell == 0 || (e.Cell & table) != 0;

    public static Dictionary<string,int>[] History(Graph g, int table) => g.Nodes
        .Select(n => n.Edges.Where(e => Enabled(e, table)).ToDictionary(e => e.Event, e => e.To)).ToArray();

    // First reach every prefix under arbitrary faults. Then find any infinite
    // reliable continuation by peeling vertices without surviving successors.
    public static Failure? Check(Graph g, int table, out int live)
    {
        if (!g.Total(table)) throw new ArgumentException("Every endpoint row needs an action");
        live = 0;
        var from = new int[g.Nodes.Length];
        Array.Fill(from, -1);
        var via = new Edge[from.Length];
        var queue = new Queue<int>();
        var reached = new List<int>();
        from[0] = 0;
        queue.Enqueue(0);

        List<Edge> Prefix(int at)
        {
            var path = new List<Edge>();
            for (; at != 0; at = from[at]) path.Add(via[at]);
            path.Reverse();
            return path;
        }

        while (queue.TryDequeue(out int at))
        {
            reached.Add(at);
            var node = g.Nodes[at];
            if (node.Error != null) return new(node.Error, Prefix(at).ToArray());
            bool advances = node.Complete;
            foreach (var e in node.Edges)
            {
                if (!Enabled(e, table)) continue;
                advances |= e.Reliable;
                live |= e.Cell;
                if (from[e.To] != -1) continue;
                from[e.To] = at;
                via[e.To] = e;
                queue.Enqueue(e.To);
            }
            if (!advances) throw new Unknown("Incomplete recovery model");
        }

        var remains = reached.ToHashSet();
        bool Survives(Edge e) => e.Reliable && Enabled(e, table) && remains.Contains(e.To);
        while (remains.RemoveWhere(i => !g.Nodes[i].Edges.Any(Survives)) > 0) { }
        if (remains.Count == 0) return null;

        int start = reached.First(remains.Contains);
        var trace = Prefix(start);
        var positions = new Dictionary<int,int>();
        while (positions.TryAdd(start, trace.Count))
        {
            var e = g.Nodes[start].Edges.First(Survives);
            trace.Add(e);
            start = e.To;
        }
        return new("recovery cycle", trace.ToArray(), positions[start]);
    }

    public static Result Infer(Graph g, int budget = 10000)
    {
        var checkedTables = new HashSet<int>();
        var successes = new List<Solution>();
        var failures = new Dictionary<int, Failure>();
        int examined = 0;

        void Refine(int table)
        {
            if (!g.Total(table) || !checkedTables.Add(table)) return;
            if (successes.Any(s => (s.Table & table) == table)) return;
            if (checkedTables.Count > budget) throw new Unknown("policy budget");

            // Reuse a failed prefix or prefix + cycle if every action in it
            // is still allowed. Network events never enter the choices to cut.
            int conflict = failures.Keys.FirstOrDefault(c => (c & table) == c);
            if (conflict == 0)
            {
                examined++;
                var bad = Check(g, table, out int live);
                if (bad == null)
                {
                    successes.RemoveAll(s => (s.Table & table) == s.Table);
                    successes.Add(new(table, live));
                    return;
                }
                conflict = bad.Cells;
                failures.TryAdd(conflict, bad);
            }
            // Every valid refinement must exclude at least one such cell.
            // Zero cells means an uncontrollable failure with no refinement.
            for (int bits = conflict; bits != 0; bits &= bits - 1)
                Refine(table & ~(bits & -bits));
        }

        Refine(g.All);
        var maxima = successes.OrderBy(s => s.Table).ToArray();
        var tables = maxima.ToDictionary(s => s, s => History(g, s.Table));
        bool StrictSubset(Solution a, Solution b) => a != b &&
            Languages.Difference(tables[a], tables[b]) == null &&
            Languages.Difference(tables[b], tables[a]) != null;
        var frontier = maxima.Where(a => !maxima.Any(b => StrictSubset(a, b))).ToArray();
        return new(maxima, frontier, failures.Values.ToArray(), examined);
    }
}
