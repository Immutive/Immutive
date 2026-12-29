// Intern each refinement in source order. Equality here is part of the user's contract.
internal static class Observation
{
    public static Plan<V, R> Compile<S, A, V, R>(
        S[] states, A[] actions, Func<S, V> view, Func<S, A, (S Next, R Reply)> move)
        where S : notnull where A : notnull where V : notnull where R : notnull
    {
        int n = states.Length, m = actions.Length;
        if (n == 0 || actions.Distinct().Count() != m || actions.Any(x => x is null))
            throw new ArgumentException("Supply a non-empty domain and distinct commands.");
        var index = new Dictionary<S, int>();
        for (int i = 0; i < n; i++) index.Add(states[i], i);
        var views = states.Select(view).ToArray();
        var raw = new (int Next, R Reply)[n, m];
        for (int i = 0; i < n; i++)
        for (int a = 0; a < m; a++)
        {
            var (next, reply) = move(states[i], actions[a]);
            if (!index.TryGetValue(next, out var j) || reply is null)
                throw new ArgumentException($"Undefined outcome at state {i}, action {a}.");
            raw[i, a] = (j, reply);
        }

        // Same view at depth 0. Each round extends agreement by one command.
        var colors = new Dictionary<V, int>();
        int[] ids = views.Select(v => Intern(colors, v)).ToArray();
        int count = colors.Count;
        var signatures = new Dictionary<(int, R, int), int>(n);
        var nextIds = new int[n];
        while (count < n)
        {
            int previous = count;
            ids.CopyTo(nextIds, 0);
            for (int a = 0; a < m; a++)
            {
                signatures.Clear();
                for (int i = 0; i < n; i++)
                {
                    var (j, reply) = raw[i, a];
                    nextIds[i] = Intern(signatures, (nextIds[i], reply, ids[j]));
                }
                count = signatures.Count;
            }
            if (previous == count) break; // Refinement never joins existing classes.
            (ids, nextIds) = (nextIds, ids);
        }

        var displays = new V[count];
        var edges = new Edge<R>[count, m];
        for (int i = 0; i < n; i++)
        {
            displays[ids[i]] = views[i];
            for (int a = 0; a < m; a++)
            {
                var (j, reply) = raw[i, a];
                bool redraw = !EqualityComparer<V>.Default.Equals(views[i], views[j]);
                edges[ids[i], a] = new(ids[j], reply, ids[i] != ids[j], redraw);
            }
        }
        return new(ids, new(displays, edges));
    }

    static int Intern<T>(Dictionary<T, int> keys, T key) where T : notnull
    {
        if (keys.TryGetValue(key, out int id)) return id;
        id = keys.Count;
        keys.Add(key, id);
        return id;
    }
}

internal readonly record struct Edge<R>(int Next, R Reply, bool Write, bool Redraw);

// No source state, command delegates or compilation data needed after initialization.
internal sealed class Machine<V, R>(V[] displays, Edge<R>[,] edges)
{
    public int Count => displays.Length;
    public int Actions => edges.GetLength(1);
    public V View(int id) => displays[id];
    public Edge<R> Move(int id, int action) => edges[id, action];
}

internal sealed record Plan<V, R>(int[] Map, Machine<V, R> Table)
{
    // Breadth first on pairs. A reply can distinguish even when both targets are identical.
    public int[]? Distinguish(int leftSourceIndex, int rightSourceIndex)
    {
        var start = (Map[leftSourceIndex], Map[rightSourceIndex]);
        if (start.Item1 == start.Item2) return null;
        bool Different(int x, int y) => !EqualityComparer<V>.Default.Equals(Table.View(x), Table.View(y));
        if (Different(start.Item1, start.Item2)) return [];

        var parent = new Dictionary<(int, int), ((int, int) From, int Via)> { [start] = default };
        var pending = new Queue<(int, int)>();
        pending.Enqueue(start);
        while (pending.TryDequeue(out var pair))
        for (int a = 0; a < Table.Actions; a++)
        {
            var l = Table.Move(pair.Item1, a);
            var r = Table.Move(pair.Item2, a);
            if (!EqualityComparer<R>.Default.Equals(l.Reply, r.Reply) || Different(l.Next, r.Next))
            {
                var path = new Stack<int>();
                path.Push(a);
                while (pair != start)
                {
                    var step = parent[pair];
                    path.Push(step.Via);
                    pair = step.From;
                }
                return path.ToArray();
            }
            if (l.Next != r.Next && parent.TryAdd((l.Next, r.Next), (pair, a)))
                pending.Enqueue((l.Next, r.Next));
        }
        throw new InvalidOperationException("Non-minimal machine.");
    }
}
