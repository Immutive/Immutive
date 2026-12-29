// Finite histories are prefix-closed. Each label identifies a full event,
// including the receiver decision. State zero starts each deterministic table.
internal static class Languages
{
    // A null result proves inclusion. The budget counts expanded state pairs.
    public static string[]? Difference(IReadOnlyList<Dictionary<string, int>> left,
        IReadOnlyList<Dictionary<string, int>> right, int budget = 100000)
    {
        if (left.Count == 0 || right.Count == 0) throw new ArgumentException("Missing initial state.");
        var exact = right.Select(row => new Dictionary<string, int>(row, StringComparer.Ordinal)).ToArray();
        var previous = new Dictionary<(int, int), ((int, int) From, string Label)>
        {
            [(0, 0)] = default
        };
        var queue = new Queue<(int, int)>();
        queue.Enqueue((0, 0));
        while (queue.TryDequeue(out var pair))
        {
            if (budget <= 0) throw new OverflowException("History comparison exhausted its state-pair budget.");
            budget--;
            var (a, b) = pair;
            foreach (string label in left[a].Keys.Order(StringComparer.Ordinal))
            {
                if (!exact[b].TryGetValue(label, out int target))
                {
                    var path = new Stack<string>();
                    path.Push(label);
                    while (pair != (0, 0))
                    {
                        var parent = previous[pair];
                        path.Push(parent.Label);
                        pair = parent.From;
                    }
                    return path.ToArray();
                }
                var next = (left[a][label], target);
                if (previous.TryAdd(next, (pair, label))) queue.Enqueue(next);
            }
        }
        return null;
    }

    internal static void Tests()
    {
        static void Expect(string[]? actual, string[]? expected)
        {
            if (actual is null ? expected is not null : expected is null || !actual.SequenceEqual(expected))
                throw new InvalidOperationException("Wrong history difference.");
        }

        Dictionary<string, int>[] loop = [new() { ["a"] = 0 }];
        Dictionary<string, int>[] cycle = [new() { ["a"] = 1 }, new() { ["a"] = 0 }];
        Dictionary<string, int>[] extra = [new() { ["a"] = 1 }, new() { ["z"] = 1, ["B"] = 1 }];
        Expect(Difference(loop, cycle, 2), null);
        Expect(Difference(cycle, loop), null);
        Expect(Difference(extra, cycle), ["a", "B"]);
        Expect(Difference(cycle, extra), ["a", "a"]);
        Expect(Difference(loop, [new() { ["a"] = 0, ["z"] = 0 }]), null);
        Expect(Difference(loop, [new(StringComparer.OrdinalIgnoreCase) { ["A"] = 0 }]), ["a"]);
        try
        {
            Difference(loop, cycle, 1);
            throw new InvalidOperationException("Incomplete search accepted.");
        }
        catch (OverflowException) { }

        // Each of four entries is absent, leads to zero, or leads to one.
        // A shortest failing word visits at most four pairs before its last
        // event. Check every ordered pair of tables by direct word replay.
        var machines = new List<Dictionary<string, int>[]>();
        for (int i = 0; i < 81; i++)
        {
            Dictionary<string, int>[] table = [new(), new()];
            int code = i;
            foreach (var row in table)
            foreach (var label in new[] { "z", "a" })
            {
                if (code % 3 != 0) row.Add(label, code % 3 - 1);
                code /= 3;
            }
            machines.Add(table);
        }
        var words = new List<string[]>();
        for (int n = 1; n <= 4; n++)
        for (int bits = 0; bits < 1 << n; bits++)
            words.Add(Enumerable.Range(0, n).Select(i => (bits >> (n - 1 - i) & 1) == 0 ? "a" : "z").ToArray());

        static bool Allows(Dictionary<string, int>[] machine, string[] word)
        {
            int state = 0;
            foreach (string label in word)
                if (!machine[state].TryGetValue(label, out state)) return false;
            return true;
        }

        foreach (var left in machines)
        foreach (var right in machines)
            Expect(Difference(left, right), words.FirstOrDefault(w => Allows(left, w) && !Allows(right, w)));
    }
}
