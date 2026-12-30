using System.Diagnostics;

namespace BusinessDataManagement;

internal static class OrderPlanningChecks
{
    private static void Check(bool result, string reason)
    {
        if (!result) throw new InvalidOperationException($"Order planning: {reason}");
    }

    private static string Ids(Route<Sale> route) => string.Join(" -> ", route.Steps.Select(x => x.Id));

    internal static void Run()
    {
        using var file = new TestFile();
        var store = new Store(file.Path);
        var catalog = store.Catalog;
        var request = new Draft("North", [new(1, 1, 13), new(2, 1, 28), new(3, 2, 3)]);
        var standard = SalesPolicy.Standard();
        var noSub = standard with { Substitutes = [] };
        SaleProblem Problem(SalesPolicy rules, Draft? draft = null) =>
            new(catalog, Book.Empty, 0, draft ?? request, rules);

        void Expect(string name, SaleProblem problem, string? first, params string[] denied)
        {
            var route = problem.Find(problem.Initial, denied.ToHashSet());
            Check(first == null ? route.Status == SearchStatus.Unreachable :
                route.Status == SearchStatus.Found && route.Steps[0].Id == first, name);
            if (first != null)
            {
                var ops = OrderDefinition.Actions(problem).Where(x => !denied.Contains(x.Id)).Reverse();
                var reversed = Planner.Find(problem.Initial, s => OrderDefinition.Goal(s, problem.Policy),
                    ops, SaleProblem.Valid);
                Check(Ids(route) == Ids(reversed) && route.Cost == reversed.Cost, "order of declarations");
                var state = route.Steps.Aggregate(problem.Initial, (s, op) => Planner.Apply(s, op, SaleProblem.Valid));
                Check(OrderDefinition.Goal(state, problem.Policy) && problem.CanBook(state) &&
                    state.Total == problem.Price(state), name + " replay");
            }
            Console.WriteLine($"{name}: {route.Status} {Ids(route)} (cost={route.Cost}, expanded={route.Expanded})");
        }

        Expect("full", Problem(standard, Checks.For(7)), "price");
        var normal = Problem(standard);
        Expect("sample", normal, "substitute:1:11");
        Expect("refuse replacement", normal, "reduce:1", "substitute:1:11");
        Expect("refuse both", normal, "omit:1", "substitute:1:11", "reduce:1");
        Expect("refuse all", normal, null, "substitute:1:11", "reduce:1", "omit:1");
        Expect("disable replacement", Problem(noSub), "reduce:1");
        Expect("minimum 41", Problem(noSub with { Minimum = 41 }), "omit:1");
        Expect("do not empty order", Problem(noSub, Checks.For(41)), null, "reduce:1");
        Expect("replacement itself ordered", Problem(standard,
            new("South", [new(1, 1, 41), new(2, 11, 47)])), "reduce:1");
        var preferLess = standard with { ReduceCost = 0 };
        Expect("prefer reduction", Problem(preferLess), "reduce:1");
        Expect("require all units", Problem(preferLess with { RequireAll = true }), "substitute:1:11");
        Expect("require all, no replacement", Problem(noSub with { RequireAll = true }), null);

        var atThreshold = Problem(standard with { BudgetCheckFromCents = 18_537 });
        var below = Problem(standard with { BudgetCheckFromCents = 18_538 });
        Expect("budget threshold", atThreshold, "substitute:1:11");
        Check(atThreshold.Find(atThreshold.Initial, new HashSet<string>()).Steps.Any(x => x.Id == "budget")
            && !below.Find(below.Initial, new HashSet<string>()).Steps.Any(x => x.Id == "budget"),
            "budget boundary");
        // Simulate a desk without budget verification. Same stock, but now
        // the planner must find an affordable offer before asking anything.
        var limited = Planner.Find(atThreshold.Initial, s => OrderDefinition.Goal(s, standard),
            OrderDefinition.Actions(atThreshold).Where(x => x.Id != "budget"), SaleProblem.Valid);
        Check(limited.Steps[0].Id == "reduce:1", "absent budget action");
        Console.WriteLine($"without budget action: {Ids(limited)}");
        var cut = new PlanSession(store, new Ledger(store), request, true, standard, limit: 1);
        Check(cut.Stage == PlanStage.Limit && cut.Expanded == 1 && cut.Proposal == null, "limit");
        Console.WriteLine("PASS changing actions, costs, constraints, goal, refusals, reverse declarations and Limit");

        // Synthetic competition: both lines can individually use #11, but
        // the two shortages together exceed 47. Only #1 has another supplier.
        var shared = new SalesPolicy([new(1, 11, 1), new(2, 11, 1), new(1, 21, 2)], 1, RequireAll: true);
        var two = new Draft("South", [new(1, 1, 70), new(2, 2, 96)]);
        var joint = Problem(shared, two);
        var solution = joint.Find(joint.Initial, new HashSet<string>());
        Check(solution.Cost == 3 && solution.Steps.Select(x => x.Id).Take(2).ToHashSet()
            .SetEquals(["substitute:1:21", "substitute:2:11"]), "avoid greedy dead end");
        Console.WriteLine($"shared substitute: {Ids(solution)} (cost={solution.Cost})");
        var session = new PlanSession(store, new Ledger(store), two, true, shared);
        session.Answer(session.Token, true);
        session.Answer(session.Token, true);
        Check(session.Stage == PlanStage.Review && session.Proposal!.Lines.Select(l => (l.Product, l.Quantity))
            .SequenceEqual([(1, 40), (2, 71), (11, 25), (21, 30)]), "shared substitute");
        session.Back(session.Token);
        session.Answer(session.Token, false);
        Check(session.Stage == PlanStage.Blocked && session.Proposal == null, "shared refusal");

        CompareQuantities(catalog);
        Measure(store);
    }

    // Independent oracle: allow both items to share a replacement, or reduce or
    // omit either one. No calls to the offer factories or planner in the oracle.
    private static void CompareQuantities(Catalog catalog)
    {
        var draft = new Draft("West", [new(1, 1, 5), new(2, 2, 5)]);
        int cases = 0, feasible = 0;
        foreach (int a in new[] { 0, 1, 3, 5 })
        foreach (int b in new[] { 0, 1, 3, 5 })
        foreach (int extra in new[] { 0, 2, 5, 8, 10 })
        foreach (int min in new[] { 1, 2 })
        foreach (bool full in new[] { false, true })
        foreach (int mask in Enumerable.Range(0, 4))
        {
            var book = Book.Empty with { Reserved = Book.Empty.Reserved.Add(1, 40 - a).Add(2, 71 - b).Add(11, 47 - extra) };
            var policy = new SalesPolicy([new(1, 11, 1), new(2, 11, 1)], min, RequireAll: full);
            var p = new SaleProblem(catalog, book, 0, draft, policy);
            var denied = new HashSet<string>();
            if ((mask & 1) != 0) denied.Add("substitute:1:11");
            if ((mask & 2) != 0) denied.Add("substitute:2:11");
            var result = p.Find(p.Initial, denied);

            IEnumerable<(int Units, int Extra, int Cost)> Possibilities(int free, int bit)
            {
                if (free == 5) { yield return (5, 0, 0); yield break; }
                if ((mask & bit) == 0) yield return (free, 5 - free, 1);
                if (full) yield break;
                if (free >= min) yield return (free, 0, 3);
                yield return (0, 0, 10);
            }
            var possible = (from x in Possibilities(a, 1)
                            from y in Possibilities(b, 2)
                            let sub = x.Extra + y.Extra
                            where sub <= extra && x.Units + y.Units + sub > 0
                            select (x.Units, y.Units, sub, cost: x.Cost + y.Cost)).ToArray();
            if (possible.Length == 0) Check(result.Status == SearchStatus.Unreachable, "expected no plan");
            else
            {
                int best = possible.Min(x => x.cost);
                Check(result.Status == SearchStatus.Found && result.Cost == best, "oracle cost");
                var sale = result.Steps.Aggregate(p.Initial, (s, op) => Planner.Apply(s, op, SaleProblem.Valid));
                var q = p.Quantities(sale);
                Check(possible.Contains((q.GetValueOrDefault(1), q.GetValueOrDefault(2), q.GetValueOrDefault(11), best)),
                    "oracle quantity");
                feasible++;
            }
            cases++;
        }
        Console.WriteLine($"PASS {cases} stock / minimum / goal / refusal combinations, {feasible} feasible, oracle quantities and costs");
    }

    private static void Measure(Store store)
    {
        var catalog = store.Catalog;
        var rules = new SalesPolicy([], 1);
        foreach (int n in new[] { 1, 5, 10, 25, 50, 100 })
        {
            var lines = Enumerable.Range(1, 200).Where(i => catalog.Get(i)!.OnHand is > 0 and < 100)
                .Take(n).Select(i => new Line(i, i, 100));
            var draft = new Draft("Stress", [.. lines]);
            var denied = new HashSet<string>();
            Route<Sale> Run(bool guided)
            {
                var p = new SaleProblem(catalog, Book.Empty, 0, draft, rules);
                return guided ? p.Find(p.Initial, denied) : Planner.Find(p.Initial,
                    s => OrderDefinition.Goal(s, rules), OrderDefinition.Actions(p), SaleProblem.Valid, 512);
            }
            string baseline = n <= 10 ? Run(false).Status.ToString() : "skipped";
            var first = Run(true);
            Check(first.Status == SearchStatus.Found && first.Cost == 3 * n, "stress");
            var samples = new List<double>();
            for (int i = 0; i < 7; i++)
            {
                long start = Stopwatch.GetTimestamp();
                Run(true);
                samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            if (n == 100)
            {
                foreach (bool reuse in new[] { false, true })
                {
                    var ledger = new Ledger(store);
                    long begin = Stopwatch.GetTimestamp();
                    long allocated = GC.GetAllocatedBytesForCurrentThread();
                    var session = new PlanSession(store, ledger, draft, true, rules, reusePlan: reuse);
                    int initial = session.Expanded, expanded = initial;
                    int accepted = 0;
                    while (session.Stage == PlanStage.Ask && accepted < n)
                    {
                        session.Answer(session.Token, true);
                        expanded += session.Expanded;
                        accepted++;
                    }
                    double elapsed = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
                    Check(reuse ? expanded == initial : expanded > initial, "search reuse");
                    Check(accepted == n && session.Stage == PlanStage.Review && ledger.Version == 0 &&
                        session.Proposal!.Lines.All(l => l.Quantity == catalog.Get(l.Product)!.OnHand), "100 answers");
                    Console.WriteLine(FormattableString.Invariant(
                        $"session reuse={reuse} answers={accepted} total_expanded={expanded} single_ms={elapsed:F2} allocated={bytes}"));
                }
            }
            Console.WriteLine(FormattableString.Invariant(
                $"shortages={n} unguided={baseline} guided={first.Status} expanded={first.Expanded} median_ms={samples.Order().ElementAt(3):F3}"));
        }
    }
}
