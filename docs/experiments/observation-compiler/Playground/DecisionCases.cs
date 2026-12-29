using static BillsIndex;
using static Checks;

internal static class DecisionCases
{
    public static readonly Condition<Bill>[] Facts = [Large, Late, Flag, Urgent];
    public static Bill[] Initial => [
        new(120_000, 1, false, true), new(5_000, 1, false, true),
        new(20_000, 0, false, true), new(20_000, 1, false, false)];

    public static void Run()
    {
        var plan = new Plan<Bill>(Rules, Facts, []);
        var original = plan.Capture(Initial);
        var q = original.Observe(Joint, atLeast: 1);
        var proof = q.Explain(original.Detach());
        Require(proof.Reasons.SequenceEqual([8, 7]) && proof.Changes.SequenceEqual([9, 10, 12]));
        Require(!proof.MayChange(Urgent) && proof.MayChange(Urgent, Flag));
        Console.WriteLine($"Reasons: {string.Join(" or ", proof.Explanations)}. May overturn: {string.Join(" or ", proof.Risks)}.");
        foreach (var change in proof.Changes)
        {
            var opposite = proof.Example(false, 15 ^ change);
            var other = q.Explain(plan.Capture(opposite).Detach());
            Require(!opposite.Any(Bills.Joint));
            Require(Plan<Bill>.Observation.Proof.Difference(proof.Counts, other.Counts) == change);
        }

        var baseRows = original.Set(0, original[0] with { Yen = 20_000 });
        var triple = q.Explain(baseRows.Detach());
        Require(proof.Check(baseRows.Detach()) == Review.Preserved && triple.Reasons.SequenceEqual([7]));
        var up = baseRows.Set(1, baseRows[1] with { Yen = 20_000 });
        Require(triple.Check(up.Detach()) == Review.Reproved);
        var onlyOne = original.Set(2, original[2] with { Yen = 5000 });
        Require(q.Explain(onlyOne.Detach()).Check(baseRows.Detach()) == Review.Alternative);
        var neither = plan.Capture(Enumerable.Repeat(default(Bill), 4).ToArray());
        Require(triple.Check(neither.Detach()) == Review.Reversed);

        var watch = q.Track(baseRows);
        var a = watch.Set(2, baseRows[2] with { Review = false });
        var b = watch.Set(0, baseRows[0] with { Review = false });
        var aCounts = q.Explain(a.Current.Detach());
        var bCounts = q.Explain(b.Current.Detach());
        Require(aCounts.Counts.SequenceEqual(bCounts.Counts) && aCounts.Yes == null && bCounts.Yes == null);
        Require(triple.Check(a.Current.Detach()) == Review.NeedRows);
        Require(a is { Yes: true, Min: 1 } && b.Yes == null && b.Inspect(1).Inspect(2).Yes == false);
        Require(a.HoldsAfter(0) && !a.HoldsAfter(1) && !b.HoldsAfter(0));
        Require(proof.Check(a.Current.Detach()) == Review.NeedRows); // two accumulated changes
        Require(bCounts.Check(baseRows.Detach()) == Review.Established);
        Require(aCounts.Example(false).Count(Bills.Joint) == 0 && aCounts.Example(true).Count(Bills.Joint) == 2);
        Console.WriteLine($"Same counts [{string.Join(",", bCounts.Counts.ToArray())}]. Counts only [{aCounts.Min},{aCounts.Max}]. " +
            $"Edited #3 [{a.Min},{a.Max}], edited #1 [{b.Min},{b.Max}]. Inspect #2 and #3: {b.Inspect(1).Inspect(2).Yes}.");

        Reject(() => proof.Check(new Plan<Bill>(Rules, Facts, []).Capture(Initial).Detach()));
        Reject(() => proof.Check(plan.Capture([]).Detach()));
        Reject(() => proof.CheckWith(plan.Observe(Joint, 2, 4, Facts), baseRows.Detach()));
        Reject(() => plan.Observe(Joint, 1, 4, Joint)); // the count was never stored
        Reject(() => plan.Observe(Joint, 1, 4, Flag, Flag));
        Reject(() => new Evidence([0, 1, 2], [0, 1], 1, 4, 1).Explain([3, 3]));
        Limit(() => new Evidence([0, 1, 2], [0, 1], 1, 4, 1, budget: 1));
        Limit(() => new Evidence([0, 1, 2], [0, 1], 1, 1_000_000, 1));

        static void Reject(Action operation)
        {
            try { operation(); throw new InvalidOperationException("Invalid evidence accepted."); }
            catch (ArgumentException) { }
        }
        static void Limit(Action operation)
        {
            try { operation(); throw new InvalidOperationException("Missing limit."); }
            catch (SearchLimit) { }
        }

        Audit(Joint, Facts);
        Audit(MachinesIndex.Stop, [MachinesIndex.Hot, MachinesIndex.Pressure, MachinesIndex.Online, MachinesIndex.Critical]);

        var plant = new Plan<Machine>(MachinesIndex.Rules,
            [MachinesIndex.Hot, MachinesIndex.Pressure, MachinesIndex.Online, MachinesIndex.Critical], []);
        var machines = plant.Capture([new(90, 15, true), new(45, 15, true), new(90, 10, true), new(90, 15, false)]);
        var stop = machines.Observe(MachinesIndex.Stop, 1);
        var first = stop.Track(machines).Set(0, machines[0] with { Running = false });
        var third = stop.Track(machines).Set(2, machines[2] with { Running = false });
        Require(first.Yes == null && first.Inspect(1).Inspect(2).Yes == false && third.Yes == true);
        Require(stop.Explain(first.Current.Detach()).Counts.SequenceEqual(stop.Explain(third.Current.Detach()).Counts));
    }

    // Replay all transitions among reachable summaries on a four-row domain.
    private static void Audit<T>(Condition<T> target, Condition<T>[] facts)
    {
        var schema = target.Owner;
        var p = new Plan<T>(schema, facts, []);
        var q = p.Observe(target, 1, 4, facts);
        var states = new Dictionary<string, (Plan<T>.AnswerData Data, Plan<T>.Observation.Proof Proof)>();
        foreach (var a in schema.Examples)
            foreach (var b in schema.Examples)
                foreach (var c in schema.Examples)
                    foreach (var d in schema.Examples)
                    {
                        var data = p.Capture([a, b, c, d]).Detach();
                        var proof = q.Explain(data);
                        states.TryAdd(string.Join(",", proof.Counts.ToArray()), (data, proof));
                    }
        int pairs = 0, shortest = 0, stable = 0, same = 0, flip = 0, unknown = 0;
        int[] methods = new int[Enum.GetValues<Review>().Length];
        foreach (var (_, old) in states.Values)
        {
            if (old.Yes == null) continue;
            foreach (var (data, fresh) in states.Values)
            {
                int changed = Plan<T>.Observation.Proof.Difference(old.Counts, fresh.Counts);
                bool keepOne = (old.Reasons[0] & changed) == 0;
                bool keepAny = !old.MayChange(changed);
                var result = old.Check(data);
                if (keepOne) shortest++;
                if (keepAny) stable++;
                if (fresh.Yes == old.Yes) same++;
                else if (fresh.Yes == null) unknown++;
                else flip++;
                Require(!keepOne || keepAny);
                Require(keepAny == (result == Review.Preserved));
                Require(result switch
                {
                    Review.NeedRows => fresh.Yes == null,
                    Review.Reversed => fresh.Yes == !old.Yes,
                    _ => old.Yes == fresh.Yes
                });
                methods[(int)result]++;
                pairs++;
            }
        }
        Require(methods.Take(5).All(x => x > 0));
        Console.WriteLine($"{typeof(T).Name} {states.Count} summaries, {pairs} pairs starting with a decision. " +
            $"Preserved by first/all/re-evaluation {shortest}/{stable}/{same}, reversed {flip}, need rows {unknown}. " +
            $"Routes {string.Join("/", methods)}.");
    }
}
