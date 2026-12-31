using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Operations;
using static Immutive.StateMachines.Recovery.ExecutionStatus;

// These are the same decisions as the single-resource sample, with independent
// expected values. Every run has one lost reply, one rejection and one confirmation.
internal static class GroupedBusiness
{
    internal static void Check(string folder)
    {
        var edited = new Edit.Order(5, 50, new(5, new(3, 10), new(1, 5)));
        Exercise<Edit.Order, Edit.Change, Edit.SaveOrder>(folder, "orders", Edit.Decide,
            new(4, 50, new(5, new(2, 10), new(1, 5))), new(4, 0, 3), new(4, 0, 5),
            "order limit", edited, new(4, edited));

        Exercise<Device.Station, Device.Release, Device.Dispense>(folder, "devices", Device.Decide,
            new(8), new(2, true), new(2, false), "open guard", new(6), new(2));

        Exercise<Import.Totals, Import.Batch, Import.Append>(folder, "imports", Import.Decide,
            new(6, 40), new(6, 1, 2, 3), new(3, 1, 2, 3), "wrong offset", new(9, 46), new(6, 6));

        Exercise<Report.Catalog, Report.Inputs, Report.Publish>(folder, "reports", Report.Decide,
            new(7), new(new(1, 8, 5, 5), new(1, 8, 5, 3)), new(new(1, 8, 5, 2), new(1, 8, 5, 3)),
            "need source rows", new(8), new(8, 3));
    }

    private static void Exercise<S, I, E>(string folder, string name, Func<S, I, Decision<S, E>> decide,
        S initial, I valid, I invalid, string reason, S after, E effect)
        where S : notnull where I : notnull where E : notnull
    {
        string path = Path.Join(folder, name);
        string witness = path + ".witness";
        var roster = new Dictionary<string, S> { ["A"] = initial, ["B"] = initial, ["C"] = initial };
        var operation = new Operation<S, I, E>(new(initial, decide), name + "/v1",
            new(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);
        var port = new Port<E>();
        Submission<I>[] requests = [new("A", "job", 0, valid), new("B", "job", 0, invalid), new("C", "job", 0, valid)];
        for (int pass = 0; pass <= 1; pass++)
        {
            using var group = pass == 0
                ? IndependentGroup<S, I, E>.Create(path, witness, roster, operation, port)
                : IndependentGroup<S, I, E>.Open(path, witness, roster, operation, port);
            var results = group.Execute(requests);
            if (results[0].Status != Uncertain || !Equals(results[0].State, initial) ||
                results[1].Status != Rejected || results[1].Error != reason ||
                results[2].Status != Completed || !Equals(results[2].State, after) ||
                group.For("A").Current != new ResourceSnapshot<S>(0, initial, "job") ||
                group.For("B").Current != new ResourceSnapshot<S>(0, initial, null) ||
                group.For("C").Current != new ResourceSnapshot<S>(1, after, null) ||
                group.Pending("A") is not { } plan || !Equals(plan.Effect, effect) || !Equals(plan.After, after) ||
                port.Calls.Count != 2 || !port.Calls[0].Equals((new RequestKey("A", "job"), effect)) ||
                !port.Calls[1].Equals((new RequestKey("C", "job"), effect)))
                throw new InvalidOperationException($"Incorrect grouped execution for {name}, pass {pass}");
        }
        Console.WriteLine($"{name} recovered: A uncertain, B rejected ({reason}), C completed, 2 calls.");
    }

    private sealed class Port<E> : IReceiver<E> where E : notnull
    {
        internal readonly List<(RequestKey, E)> Calls = [];
        public ReceiverContract Contract => new(ReplaySafety.None);
        public EffectOutcome Apply(RequestKey key, E effect, CancellationToken token)
        {
            Calls.Add((key, effect));
            return key.ResourceId == "A" ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
        }

        public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, E effect, CancellationToken token) =>
            new(Apply(key, effect, token));
    }
}
