// All accepted programs have an exact finite state codec and total binary input.
internal sealed record Bounds(int Product, int[][] Raw, int[] Classes, int[][] Reduced)
{
    public int Width => Reduced.Length;

    public static Bounds Derive(Machine program)
    {
        var order = new List<int> { 0 };
        var index = new Dictionary<int, int> { [0] = 0 };
        var rows = new List<int[]>();
        for (int i = 0; i < order.Count; i++)
        {
            int[] row = new int[4];
            for (int j = 0; j < 4; j += 2)
            {
                var (next, reply) = program.Step(order[i], j == 0);
                if ((uint)next >= (1u << program.Bits)) throw new InvalidDataException("State escaped");
                if (index.TryAdd(next, order.Count)) order.Add(next);
                row[j] = index[next];
                row[j+1] = reply ? 1 : 0;
            }
            rows.Add(row);
        }

        // #334 uses progressively longer suffixes. A constant view makes only
        // the sequence of Boolean replies observable, never the private state.
        var plan = Observation.Compile(Enumerable.Range(0, rows.Count).ToArray(), new[] { 0, 2 },
            _ => 0, (i, j) => (rows[i][j], rows[i][j+1]));
        int[][] reduced = new int[plan.Table.Count][];
        for (int i = 0; i < reduced.Length; i++)
        {
            var a = plan.Table.Move(i, 0);
            var b = plan.Table.Move(i, 1);
            reduced[i] = [a.Next, a.Reply, b.Next, b.Reply];
        }
        var result = new Bounds(1 << program.Bits, rows.ToArray(), plan.Map, reduced);
        result.Check();
        return result;
    }

    public void Check()
    {
        // Inductive certificate: reset has color zero, every reachable edge
        // commutes with the map, and replies are preserved for both commands.
        if (Classes[0] != 0 || Classes.Length != Raw.Length || Width == 0)
            throw new InvalidDataException("Invalid reset or map");
        for (int i = 0; i < Raw.Length; i++)
        for (int j = 0; j < 4; j += 2)
        {
            var edge = Reduced[Classes[i]];
            if (Classes[Raw[i][j]] != edge[j] || Raw[i][j+1] != edge[j+1])
                throw new InvalidDataException("Not a reply-preserving quotient");
        }
    }

    public int[] Layers(int horizon)
    {
        // Number of different residual behaviors after exactly d inputs
        // when at most horizon-d further inputs may be observed.
        var layers = new HashSet<int>[horizon+1];
        layers[0] = [0];
        for (int d = 1; d <= horizon; d++)
            layers[d] = layers[d-1].SelectMany(i => new[] { Raw[i][0], Raw[i][2] }).ToHashSet();
        int[] sizes = new int[horizon+1], colors = new int[Raw.Length];
        for (int d = horizon; d >= 0; d--)
        {
            sizes[d] = layers[d].Select(i => colors[i]).Distinct().Count();
            var ids = new Dictionary<(int, int, int, int), int>();
            colors = Raw.Select(r =>
            {
                var signature = (r[1], colors[r[0]], r[3], colors[r[2]]);
                ids.TryAdd(signature, ids.Count);
                return ids[signature];
            }).ToArray();
        }
        return sizes;
    }
}
