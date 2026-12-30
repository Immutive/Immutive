using System.Numerics;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using Operations;

internal static class DomainChecks
{
    internal static void Run()
    {
        // Only two edits in this alphabet can be saved, in this order.
        Edit.Order initial = new(4, 50, new(5, new(2, 10), new(1, 5)));
        Edit.Order atLimit = new(5, 50, new(5, new(2, 10), new(5, 5)));
        Edit.Order reduced = new(6, 50, new(5, new(1, 10), new(5, 5)));
        Check(nameof(Edit), new StateMachine<Edit.Order, Edit.Change, Edit.SaveOrder>(initial, Edit.Decide),
            [new(4, 1, 5), new(4, 1, 6), new(4, 2, 0), new(4, 1, -1), new(5, 0, 1), new(5, 0, 3)],
            new()
            {
                [(initial, new(4, 1, 5))] = (atLimit, new(4, atLimit)),
                [(atLimit, new(5, 0, 1))] = (reduced, new(5, reduced))
            }, reduced);

        Check(nameof(Import), new StateMachine<Import.Totals, Import.Batch, Import.Append>(new(3, 10), Import.Decide),
            [new(3, 4, 5, 6), new(0, 4, 5, 6), new(3, 4, -5, 6), new(6, 7, 8, 9), new(6, 7, 8, -9)],
            new()
            {
                [(new(3, 10), new(3, 4, 5, 6))] = (new(6, 25), new(3, 15)),
                [(new(6, 25), new(6, 7, 8, 9))] = (new(9, 49), new(6, 24))
            }, new(9, 49));

        // Build admissible releases by partitioning stock into retained and dispensed units.
        var releases = from units in Enumerable.Range(-1, 11)
                       from closed in new[] { false, true }
                       select new Device.Release(units, closed);
        var plans = new Dictionary<(Device.Station, Device.Release), (Device.Station, Device.Dispense)>();
        for (int kept = 0; kept < 8; kept++)
            for (int sent = 1; sent + kept <= 8; sent++)
                plans.Add((new(kept + sent), new(sent, true)), (new(kept), new(sent)));
        Check(nameof(Device), new StateMachine<Device.Station, Device.Release, Device.Dispense>(new(8), Device.Decide),
            releases.ToArray(), plans, new(0));
        CheckReport();
    }

    private static void CheckReport()
    {
        // Enumerate actual sets of rows. Equal summary counts may hide different intersections.
        var summaries = from n in Enumerable.Range(0, 5)
                        from paid in Enumerable.Range(0, 1 << n)
                        from shipped in Enumerable.Range(0, 1 << n)
                        group BitOperations.PopCount((uint)(paid & shipped)) by
                            (n, Paid: BitOperations.PopCount((uint)paid), Shipped: BitOperations.PopCount((uint)shipped));
        List<Report.Inputs> inputs =
        [
            new(new(1, 7, 4, 4), new(2, 7, 4, 2)), // different populations
            new(new(1, 7, 4, 4), new(1, 8, 4, 2)), // different revisions
            new(new(1, 7, 4, 5), new(1, 7, 4, 2))  // impossible count
        ];
        var plans = new Dictionary<(Report.Catalog, Report.Inputs), (Report.Catalog, Report.Publish)>();
        foreach (var summary in summaries)
        {
            var (population, paid, shipped) = summary.Key;
            var overlaps = summary.Distinct().ToArray();
            foreach (int revision in new[] { 7, 8 })
            {
                Report.Inputs input = new(new(1, revision, population, paid), new(1, revision, population, shipped));
                inputs.Add(input);
                if (overlaps.Length != 1) continue;
                for (int last = 6; last < revision; last++)
                    plans.Add((new(last), input), (new(revision), new(revision, overlaps[0])));
            }
        }
        Check(nameof(Report), new StateMachine<Report.Catalog, Report.Inputs, Report.Publish>(new(6), Report.Decide),
            inputs.ToArray(), plans, new(8));
    }

    // An unlisted pair must be refused without changing the state.
    private static void Check<S, I, E>(string name, StateMachine<S, I, E> machine, I[] inputs,
        Dictionary<(S, I), (S State, E Effect)> plans, S goal)
        where S : struct where I : struct where E : struct
    {
        int states = plans.Values.Select(p => p.State).Append(machine.Initial).Distinct().Count();
        var graph = machine.Explore(inputs, maxStates: states);
        var steps = graph.EveryStep((s, i, r) => plans.TryGetValue((s, i), out var plan)
            ? r.Accepted && r.State.Equals(plan.State) && r.Effect.Equals(plan.Effect)
            : !r.Accepted && r.State.Equals(s));
        if (!graph.IsComplete || graph.StateCount != states || steps.Verdict != Verdict.Satisfied
            || graph.CanReachFromEveryState(s => s.Equals(goal)).Verdict != Verdict.Satisfied)
            throw new InvalidOperationException($"{name} failed, step trace [{string.Join(", ", steps.Trace)}]");
        Console.WriteLine($"{name} {inputs.Length} inputs, {states} states, {graph.TransitionCount} steps, {plans.Count} accepted");
    }
}
