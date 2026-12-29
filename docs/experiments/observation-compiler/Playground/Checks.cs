using static OrdersIndex;

internal static class Checks
{
    static int counts, proofs, reads, refused, edits;
    public static void Require(bool ok, string message = "Incorrect observation")
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    public static void Run()
    {
        Func<Order, bool>[] orders = [Orders.Large, Orders.Late, Orders.Either, Orders.One, Orders.Both,
            Orders.Clear, Orders.VeryLarge, Orders.Duplicate, Orders.Impossible, Orders.Always];
        Func<Reading, bool>[] plant = [Plant.Hot, Plant.Pressure, Plant.Alarm, Plant.Stop, Plant.Unavailable, Plant.Normal];
        Func<Edge, bool>[] edges = [Limits.Bottom, Limits.Top, Limits.Outside, Limits.Middle, Limits.Test];
        int[] values = [int.MinValue, int.MinValue+1, -1, 0, 1, 2, 11, 12, 13, 78, 79, 80, 81, 9998, 9999,
            10000, 10001, 49999, 50000, 50001, int.MaxValue-1, int.MaxValue];
        foreach (int x in values)
            foreach (int y in values)
                foreach (bool flag in new[] { false, true })
                {
                    Compare(Rules, orders, new(x, y, flag));
                    Compare(PlantIndex.Rules, plant, new(x, y, flag));
                    Compare(LimitsIndex.Rules, edges, new(x, flag, !flag, y));
                }
        Require(Rules.Signatures.Length == 6 && PlantIndex.Rules.Signatures.Length == 5);
        Require(LimitsIndex.Rules.Cells == 6);
        Console.WriteLine("3 classifiers: 2904 boundary rows, " +
            string.Join(", ", new[] { Stats(Rules), Stats(PlantIndex.Rules), Stats(LimitsIndex.Rules) }));
        static string Stats<T>(Schema<T> s) => $"{typeof(T).Name} {s.Cells} cells -> {s.Signatures.Length} classes";
        All(Rules, orders);
        All(PlantIndex.Rules, plant);
        Console.WriteLine($"All count subsets: {counts} formulas, {proofs} counterexamples (replayed).");
        Console.WriteLine($"Mixed plans: {reads} reads, {refused} unknowns with witnesses, {edits} edits.");
        PositionProof.Run();

        ProbeChecks();
        BoundsChecks.Run();
        Decisions(Large, Late, Both, VeryLarge,
            (a, b) => new Order(a ? 12_000 : 3_000, b ? 1 : 0, false), Orders.Both, Orders.VeryLarge);
        Decisions(PlantIndex.Hot, PlantIndex.Pressure, PlantIndex.Stop, PlantIndex.Unavailable,
            (a, b) => new Reading(a ? 90 : 45, b ? 15 : 10, false), Plant.Stop, Plant.Unavailable);
        var plan = new Plan<Order>(Rules, [Large, Late, One], [Both]);
        Require(plan.Explain(Both) == "(Large + Late - One) / 2");
        var missing = new Plan<Order>(Rules, [Large, Late], []);
        var unknown = missing.Derive(Both);
        Require(unknown.Method == Route.Insufficient);
        var (left, right) = unknown.Counterexample();
        Console.WriteLine($"Large and Late alone: {string.Join(" | ", left)} vs {string.Join(" | ", right)}");
        // Universal non-determinacy does not mean every specific snapshot is ambiguous.
        var zeros = missing.Capture([new(1, 2, false)]);
        Require(zeros.Count(Large) == 0 && zeros.Count(Both) == null); // actual intersection must be empty
        var p = new Plan<Order>(Rules, [Large], [Late]);
        Order[] original = [new(40_000, 2, false), new(900, 1, false)];
        var a = p.Capture(original);
        original[0] = default;
        var b = a.Set(0, a[0] with { Yen = 60_000 });
        Require(a[0].Yen == 40_000 && b[0].Yen == 60_000 && b.SharesCounts(a) && b.SharesIndex(a));
        var c = b.Set(0, b[0] with { Paid = true });
        Require(c.First(Late) == 1 && b.First(Late) == 0 && c.SharesCounts(b) && !c.SharesIndex(b));
        Require(a.Set(0, a[0]) == a);
        try { unknown.Read(a.Detach()); throw new InvalidOperationException("Mixed plans accepted."); }
        catch (ArgumentException) { }
        Require(new Plan<Order>(Rules, [Late, Either], [Large]).Derive(Both).Method == Route.Both);
        Require(new Plan<Reading>(PlantIndex.Rules, [PlantIndex.Hot, PlantIndex.Alarm], [PlantIndex.Pressure])
            .Derive(PlantIndex.Stop).Method == Route.Both);
    }

    static void ProbeChecks()
    {
        try
        {
            _ = new PositionPlan(Enumerable.Range(0, 9).ToArray(), [0, 1, 2, 3], true, true);
            throw new InvalidOperationException("Missing projection limit.");
        }
        catch (NotSupportedException) { }
        var p = new Plan<Order>(Rules, [Large, Late], [Late], trackGroups: true);
        var q = p.Prepare(Both);
        var noIndex = new Plan<Order>(Rules, [Large, Late], []);
        var full = noIndex.Prepare(Both);
        var canInfer = new Plan<Order>(Rules, [Large, Late, Either], [Late], trackGroups: true);
        var zero = canInfer.Prepare(Both);
        Order[] items = [new(5000, 0, false), new(15_000, 0, false), new(5000, 1, false), new(15_000, 1, false)];
        for (int code = 0; code < 4096; code++)
        {
            var rows = Enumerable.Range(0, 6).Select(i => items[(code >> (2 * i)) & 3]).ToArray();
            var a = p.Capture(rows);
            int late = rows.Count(Orders.Late), expected = rows.Count(Orders.Both);
            var answer = a.Ask(q);
            Require(answer.Count == expected && answer.RowsRead == Math.Min(late, 6 - late));
            Require(noIndex.Capture(rows).Ask(full).RowsRead == 6 && canInfer.Capture(rows).Ask(zero).RowsRead == 0);
            var b = a.Set(2, items[3]);
            Require(b.Ask(q).Count == expected + (Orders.Both(rows[2]) ? 0 : 1));
            Require(a.Ask(q) == answer);
        }
        try { noIndex.Capture(items).Ask(q); throw new InvalidOperationException("Mixed plans accepted."); }
        catch (ArgumentException) { }
        Console.WriteLine("4096 placements x 3 read strategies + forks. Minority, complement, full and zero reads verified.");
    }

    static void Decisions<T>(Condition<T> a, Condition<T> b, Condition<T> both, Condition<T> hidden,
        Func<bool, bool, T> make, Func<T, bool> direct, Func<T, bool> other)
    {
        int checkedCount = 0;
        foreach (bool indexed in new[] { false, true })
        {
            var plan = new Plan<T>(a.Owner, [a, b], indexed ? [b] : [], trackGroups: indexed);
            var question = plan.Compare(both, a, b);
            var secondary = plan.Compare(hidden, a, b);
            Require(plan.Capture([]).AtLeast(question, 0).Yes);
            var one = plan.Capture([make(true,true),make(false,true),make(true,false),
                make(false,false),make(false,false),make(false,false)]).AtLeast(question, 1);
            Require(one is { Yes: true, RowsRead: 1, Min: 1, Max: 2 });
            var all = plan.Capture(Enumerable.Repeat(make(typeof(T) == typeof(Order), false), 7).ToArray());
            Require(all.AtLeast(secondary, 1) is { Yes: false, RowsRead: 7 });
            for (int mask = 0; mask < 4096; mask++)
            {
                var rows = Enumerable.Range(0, 6)
                    .Select(i => make((mask & (1 << i)) != 0, (mask & (64 << i)) != 0)).ToArray();
                var prior = plan.Capture(rows);
                Verify(prior, question, rows.Count(direct));
                var branch = prior.Set(1, rows[1] = a.Owner.Examples[mask % a.Owner.Examples.Length]);
                Verify(branch, question, rows.Count(direct));
                Verify(branch, secondary, rows.Count(other));
                Require(prior.AtLeast(question, 1).Yes == (direct(prior[1]) || rows.Where((_, i) => i != 1).Any(direct)));
            }

            void Verify(Plan<T>.Snapshot snapshot, Plan<T>.Threshold q, int expected)
            {
                var (min, max) = q.Range(snapshot.Detach());
                Require(min <= expected && expected <= max);
                for (int k = 0; k <= 7; k++)
                {
                    var result = snapshot.AtLeast(q, k);
                    Require(result.Yes == (expected >= k) && (result.Yes ? result.Min >= k : result.Max < k));
                    Require(min <= result.Min && result.Min <= expected && expected <= result.Max && result.Max <= max);
                    Require((result.RowsRead == 0) == (k <= min || k > max));
                    checkedCount++;
                }
            }
        }
        Console.WriteLine($"{typeof(T).Name}: {checkedCount} threshold decisions, with and without an index.");
    }

    static void Compare<T>(Schema<T> schema, Func<T, bool>[] funcs, T row)
    {
        int result = 0;
        for (int i = 0; i < funcs.Length; i++) if (funcs[i](row)) result |= 1 << i;
        Require(schema.Classify(row) == result && schema.Signatures.Contains(result), "Generator disagrees with C#");
    }

    static void All<T>(Schema<T> schema, Func<T, bool>[] tests)
    {
        var all = Enumerable.Range(0, tests.Length).Select(i => schema[i]).ToArray();
        var examples = schema.Examples;
        for (int i = 0; i < examples.Length; i++)
        {
            Compare(schema, tests, examples[i]);
            Require(schema.Classify(examples[i]) == schema.Signatures[i]);
        }
        for (int mask = 0; mask < (1 << tests.Length); mask++)
        {
            var known = all.Where(x => (mask & (1 << x.Id)) != 0).ToArray();
            var plan = new Plan<T>(schema, known, []);
            var oneOfEach = examples.Select(x => plan.Capture([x]).Detach()).ToArray();
            foreach (var target in all)
            {
                var query = plan.Derive(target);
                if (query.Method == Route.Insufficient)
                {
                    Replay(query, known, [], target);
                    proofs++;
                }
                else
                {
                    // Linearity extends equality on each singleton to arbitrary multisets.
                    for (int i = 0; i < examples.Length; i++)
                        Require(query.Read(oneOfEach[i]) == (tests[target.Id](examples[i]) ? 1 : 0));
                    counts++;
                }
            }
        }

        var rng = new Random(346);
        for (int test = 0; test < 64; test++)
        {
            var known = all.Where(_ => rng.Next(3) == 0).ToArray();
            var first = all.Where(_ => rng.Next(2) == 0).ToArray();
            foreach (bool share in new[] { true, false })
            {
                var plan = new Plan<T>(schema, known, first, share);
                var queries = all.Select(plan.Derive).ToArray();
                var tracked = new Plan<T>(schema, known, first, share, trackGroups: true);
                var probe = tracked.Prepare(all[test % all.Length]);
                foreach (var target in all)
                    if (queries[target.Id].Method == Route.Insufficient)
                    {
                        Replay(queries[target.Id], known, first, target);
                        refused++;
                    }
                T Pick() => examples[rng.Next(examples.Length)];
                int n = new[] { 0, 1, 63, 64, 65, 127, 128, 129, 1001 }[test % 9];
                T[] data = Enumerable.Range(0, n).Select(_ => Pick()).ToArray();
                var snapshot = plan.Capture(data);
                var watching = tracked.Capture(data);
                var referenceTest = tests[test % tests.Length];
                Require(watching.Ask(probe).Count == data.Count(referenceTest));
                Verify(snapshot, data);
                if (n == 0) continue;
                var branch = snapshot;
                var copy = (T[])data.Clone();
                foreach (int i in new[] { 0, n - 1, n / 2, rng.Next(n) })
                {
                    copy[i] = Pick();
                    branch = branch.Set(i, copy[i]);
                    Verify(branch, copy);
                    watching = watching.Set(i, copy[i]);
                    Require(watching.Ask(probe).Count == copy.Count(referenceTest));
                    edits++;
                }
                Verify(snapshot, data);

                void Verify(Plan<T>.Snapshot state, T[] reference)
                {
                    foreach (var item in first)
                        Require(state.First(item) == Array.FindIndex(reference, x => tests[item.Id](x)));
                    for (int i = 0; i < queries.Length; i++)
                    {
                        var result = queries[i].Read(state.Detach());
                        Require(result == null ? queries[i].Method == Route.Insufficient : result == reference.Count(tests[i]));
                        reads++;
                    }
                }
            }
        }

        void Replay(Plan<T>.Query q, Condition<T>[] known, Condition<T>[] first, Condition<T> target)
        {
            var (l, r) = q.Counterexample();
            Require(l.Length == r.Length && l.Count(tests[target.Id]) != r.Count(tests[target.Id]));
            foreach (var condition in known) Require(l.Count(tests[condition.Id]) == r.Count(tests[condition.Id]));
            foreach (var condition in first)
                Require(l.Select(tests[condition.Id]).SequenceEqual(r.Select(tests[condition.Id])));
        }
    }
}
