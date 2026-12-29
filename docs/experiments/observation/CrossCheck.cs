internal static class CrossCheck
{
    // Collide deliberately in the source, action, view and reply dictionaries.
    private readonly record struct Key(int Value)
    {
        public override int GetHashCode() => 0;
    }

    public static void Run()
    {
        int models = 0, pairs = 0, edges = 0;
        void Check(int[] view, (int Next, int Reply)[,] moves, string name)
        {
            int n = view.Length, m = moves.GetLength(1);
            var states = Enumerable.Range(10, n).Select(i => new Key(i)).ToArray();
            var actions = Enumerable.Range(20, m).Select(i => new Key(i)).ToArray();
            var plan = Observation.Compile(states, actions, s => new Key(view[s.Value - 10]), (s, a) =>
            {
                var step = moves[s.Value - 10, a.Value - 20];
                return (states[step.Next], new Key(step.Reply));
            });
            void Require(bool ok, string where)
            {
                if (!ok) throw new InvalidOperationException($"{name}: {where}");
            }

            // Solve shortest distances backwards on the original pairs, never using the compiled table.
            // A different view costs zero commands. A different reply costs one even if both views agree.
            const int infinity = int.MaxValue / 2;
            var distance = new int[n, n];
            for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
                distance[i, j] = view[i] == view[j] ? infinity : 0;
            bool changed;
            do
            {
                changed = false;
                for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                for (int a = 0; a < m; a++)
                {
                    var l = moves[i, a];
                    var r = moves[j, a];
                    int candidate = l.Reply == r.Reply ? 1 + distance[l.Next, r.Next] : 1;
                    if (candidate >= distance[i, j]) continue;
                    distance[i, j] = candidate;
                    changed = true;
                }
            } while (changed);

            var ids = new HashSet<int>();
            for (int i = 0; i < n; i++)
            {
                int id = plan.Map[i];
                ids.Add(id);
                Require(plan.Table.View(id).Value == view[i], $"view {i}");
                for (int a = 0; a < m; a++)
                {
                    var step = moves[i, a];
                    var edge = plan.Table.Move(id, a);
                    Require(edge.Next == plan.Map[step.Next] && edge.Reply.Value == step.Reply &&
                            edge.Write == (distance[i, step.Next] != infinity) &&
                            edge.Redraw == (view[i] != view[step.Next]), $"edge {i}/{a}");
                    edges++;
                }
                for (int j = 0; j < n; j++)
                {
                    var witness = plan.Distinguish(i, j);
                    bool equal = distance[i, j] == infinity;
                    Require((id == plan.Map[j]) == equal && (witness is null) == equal, $"pair {i}/{j}");
                    pairs++;
                    if (witness is null) continue;
                    Require(witness.Length == distance[i, j], $"length {i}/{j}");
                    int x = i, y = j;
                    bool differs = view[x] != view[y];
                    foreach (int a in witness)
                    {
                        var l = moves[x, a];
                        var r = moves[y, a];
                        (x, y) = (l.Next, r.Next);
                        differs |= l.Reply != r.Reply || view[x] != view[y];
                    }
                    Require(differs, $"replay {i}/{j}");
                }
            }
            Require(ids.Count == plan.Table.Count, "unused table row");
            models++;
        }

        // All binary views and replies, with every possible transition (including self-loops).
        foreach (var (n, m) in new[] { (2, 2), (3, 1) })
        for (int code = 0; code < (1 << n) * (int)Math.Pow(2 * n, n * m); code++)
        {
            var moves = new (int, int)[n, m];
            int rest = code >> n;
            for (int i = 0; i < n; i++)
            for (int a = 0; a < m; a++, rest /= 2 * n)
                moves[i, a] = (rest % n, rest / n % 2);
            Check(Enumerable.Range(0, n).Select(i => (code >> i) & 1).ToArray(), moves, $"{n}x{m} #{code}");
        }

        var random = new Random(334);
        for (int k = 0; k < 128; k++)
        {
            int n = random.Next(1, 13), m = random.Next(1, 5);
            var moves = new (int, int)[n, m];
            for (int i = 0; i < n; i++)
            for (int a = 0; a < m; a++)
                moves[i, a] = (random.Next(n), random.Next(1 + k % 3));
            Check(Enumerable.Range(0, n).Select(_ => random.Next(1 + k % 4)).ToArray(), moves, $"seed 334 #{k}");
        }

        static void Reject(int[] states, int[] actions, int next)
        {
            try { Observation.Compile(states, actions, s => s, (s, a) => (next, true)); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("Accepted duplicate key or out-of-domain transition");
        }
        Reject([0, 0], [1], 0);
        Reject([0], [1, 1], 0);
        Reject([0], [1], 2);
        Console.WriteLine($"Cross-check: {models} models, {edges} edges, {pairs} ordered pairs, 3 invalid definitions");
    }
}
