// Bounded, deterministic, partial input/output systems. A missing transition
// ends this word and must never be compared as a business reply.
internal readonly record struct Output<R>(R? Value) where R : struct;
internal sealed record Graph<A, R>(A[] Alphabet, int Root, Machine<int, Output<R>> Table)
    where A : notnull where R : struct
{
    public Graph<A, R> Minimize()
    {
        // Feed only frozen data to #334. Its refinement sees the remaining
        // horizon, availability and every observable result on each edge.
        var plan = Observation.Compile(
            Enumerable.Range(0, Table.Count).ToArray(), Enumerable.Range(0, Alphabet.Length).ToArray(),
            Table.View, (i, a) =>
            {
                var edge = Table.Move(i, a);
                return (edge.Next, edge.Reply);
            });
        return new(Alphabet, plan.Map[Root], plan.Table);
    }

    public R? Replay(A[] word, int length)
    {
        int id = Root;
        for (int i = 0; i < length; i++)
        {
            if (Table.View(id) == 0) throw new ArgumentOutOfRangeException(nameof(length));
            int action = Array.IndexOf(Alphabet, word[i]);
            var edge = Table.Move(id, action);
            if (i + 1 == length) return edge.Reply.Value;
            if (!edge.Reply.Value.HasValue) throw new ArgumentException("unavailable prefix");
            id = edge.Next;
        }
        throw new ArgumentOutOfRangeException(nameof(length));
    }
}

internal enum Finding { Difference, Incomplete, PartialDomain, MatchWithinBound }
internal sealed record Search<A>(A[]? Difference, A[]? Gap, int Pairs, bool Cut)
{
    public Finding Finding => Difference != null ? Finding.Difference :
        Cut ? Finding.Incomplete : Gap != null ? Finding.PartialDomain : Finding.MatchWithinBound;
}

internal static class Comparison
{
    public static Graph<A, R> Record<S, A, R>(
        S initial, A[] alphabet, int depth, Func<S, A, (S Next, R? Value)> step)
        where S : notnull where A : notnull where R : struct
    {
        if (depth < 1 || alphabet.Length == 0 || alphabet.Distinct().Count() != alphabet.Length)
            throw new ArgumentException("Positive horizon and distinct inputs required.");
        var index = new Dictionary<(int, S), int>();
        var nodes = new List<(int Remaining, S State)>();
        var rows = new List<Edge<Output<R>>[]>();
        int Add(int remaining, S state)
        {
            if (index.TryGetValue((remaining, state), out var found)) return found;
            int id = nodes.Count;
            nodes.Add((remaining, state));
            index.Add((remaining, state), id);
            return id;
        }

        int terminal = Add(0, initial);
        int root = Add(depth, initial);
        for (int i = 0; i < nodes.Count; i++)
        {
            var (remaining, state) = nodes[i];
            var row = new Edge<Output<R>>[alphabet.Length];
            rows.Add(row);
            if (remaining == 0) continue; // default edges loop to terminal 0
            for (int a = 0; a < row.Length; a++)
            {
                var (next, value) = step(state, alphabet[a]);
                int j = remaining == 1 || !value.HasValue ? terminal : Add(remaining - 1, next);
                row[a] = new(j, new(value), i != j, remaining != nodes[j].Remaining);
            }
        }
        var edges = new Edge<Output<R>>[nodes.Count, alphabet.Length];
        for (int i = 0; i < nodes.Count; i++)
        for (int a = 0; a < alphabet.Length; a++) edges[i, a] = rows[i][a];
        return new(alphabet.ToArray(), root, new(nodes.Select(n => n.Remaining).ToArray(), edges));
    }

    // The first unequal edge in #334's total-machine search could be a missing
    // event. Walk the product on the common domain and keep that gap separately.
    public static Search<A> Compare<A, R>(Graph<A, R> left, Graph<A, R> right, int budget = int.MaxValue)
        where A : notnull where R : struct
    {
        var l = left.Table;
        var r = right.Table;
        var start = (left.Root, right.Root);
        if (!left.Alphabet.SequenceEqual(right.Alphabet) || l.View(left.Root) != r.View(right.Root))
            throw new ArgumentException("Use the same inputs and horizon.");
        var parents = new Dictionary<(int, int), ((int, int) From, A Action)> { [start] = default };
        var queue = new Queue<(int, int)>();
        queue.Enqueue(start);
        A[]? gap = null, difference = null;
        int pairs = 0;
        while (queue.TryDequeue(out var pair))
        {
            if (pairs >= budget) return new(difference, gap, pairs, true);
            pairs++;
            for (int a = 0; a < left.Alphabet.Length; a++)
            {
                var x = l.Move(pair.Item1, a);
                var y = r.Move(pair.Item2, a);
                var action = left.Alphabet[a];
                if (!x.Reply.Value.HasValue || !y.Reply.Value.HasValue)
                {
                    if (x.Reply.Value.HasValue != y.Reply.Value.HasValue) gap ??= Path(pair, action);
                    continue;
                }
                if (x.Reply != y.Reply)
                {
                    difference ??= Path(pair, action);
                    continue;
                }
                var next = (x.Next, y.Next);
                if (l.View(x.Next) != 0 && parents.TryAdd(next, (pair, action))) queue.Enqueue(next);
            }
        }
        return new(difference, gap, pairs, false);

        A[] Path((int, int) pair, A action)
        {
            var result = new Stack<A>();
            result.Push(action);
            while (pair != start)
            {
                var step = parents[pair];
                result.Push(step.Action);
                pair = step.From;
            }
            return result.ToArray();
        }
    }
}
