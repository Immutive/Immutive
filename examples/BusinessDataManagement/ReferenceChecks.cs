namespace BusinessDataManagement;

// The two planners use the same quantity domain. This isolates derivation of
// operations from quantity generation. Cases here have a unique cheapest basket.
internal static class ReferenceChecks
{
    internal static void Run()
    {
        using var file = new TestFile();
        var catalog = new Store(file.Path).Catalog;
        int found = 0, blocked = 0, limited = 0, budget = 0;

        void Compare(Draft request, SalesPolicy policy, HashSet<string> denied, int limit = 512)
        {
            var p = new SaleProblem(catalog, Book.Empty, 0, request, policy);
            var reference = p.Find(p.Initial, denied, limit);
            var model = p.Derive();
            var actual = model.Find(model.Initial, denied, limit);
            void Check(bool ok, string detail)
            {
                if (!ok) throw new InvalidOperationException(
                    $"Reference mismatch: {detail}, {request.Customer}, {policy}, denied={string.Join(",", denied)}");
            }

            Check(reference.Status == actual.Status, "reachability");
            if (actual.Status != SearchStatus.Found)
            {
                Check(actual.Steps.Count == 0 && reference.Steps.Count == 0, "partial path");
                if (actual.Status == SearchStatus.Limit) limited++;
                else blocked++;
                return;
            }

            var before = reference.Steps.Aggregate(p.Initial, (s, op) => Planner.Apply(s, op, SaleProblem.Valid));
            var after = actual.Steps.Aggregate(model.Initial, (s, op) => Planner.Apply(s, op, model.Valid));
            Check(OrderDefinition.Goal(before, policy) && model.CanPublish(after), "replay");
            Check(reference.Cost == actual.Cost && before.Total == after.Document!.Total &&
                p.DraftFor(before).Lines.SequenceEqual(p.DraftFor(after).Lines), "cost, price or quantities");
            // Price and stock may now share a projection. Compare externally
            // visible decisions without imposing an order on independent questions.
            var expected = reference.Steps.Where(op => op.Kind == StepKind.Question).Select(op => op.Id);
            var questions = actual.Steps.Where(op => op.Kind == StepKind.Question).Select(op => op.Id).ToArray();
            Check(expected.Order().SequenceEqual(questions.Order()) && !questions.Any(denied.Contains) &&
                actual.Steps.Where(op => op.Kind is StepKind.Review or StepKind.Commit)
                    .Select(op => op.Kind).SequenceEqual([StepKind.Review, StepKind.Commit]), "consent");
            if (questions.Contains("budget")) budget++;
            found++;
        }

        var sample = new Draft("North", [new(1, 1, 13), new(2, 1, 28), new(3, 2, 3)]);
        var standard = SalesPolicy.Standard();
        foreach (int minimum in new[] { 40, 41 })
        foreach (bool full in new[] { false, true })
        foreach (long threshold in new long[] { 18_536, 18_537, 18_538 })
        foreach (int mask in Enumerable.Range(0, 16))
        {
            string[] ids = ["substitute:1:11", "reduce:1", "omit:1", "budget"];
            Compare(sample, standard with { Minimum = minimum, RequireAll = full, BudgetCheckFromCents = threshold },
                ids.Where((_, i) => (mask & (1 << i)) != 0).ToHashSet());
        }
        Compare(Checks.For(7), standard, []);
        Compare(sample, standard with { Substitutes = [] }, []);
        Compare(sample, standard with { ReduceCost = 0 }, []);
        Compare(sample, standard, [], limit: 1);
        var shared = new Draft("South", [new(1, 1, 70), new(2, 2, 96)]);
        var policy = new SalesPolicy([new(1, 11, 1), new(2, 11, 1), new(1, 21, 2)], 1, RequireAll: true);
        Compare(shared, policy, []);
        Compare(shared, policy, ["substitute:1:21"]);
        if (found == 0 || blocked == 0 || limited != 1 || budget == 0)
            throw new InvalidOperationException("Incomplete reference coverage.");
        Console.WriteLine($"PASS #492 vs derived (shared quantity domain): {found} found ({budget} budget), {blocked} unreachable, {limited} limit");
    }
}
