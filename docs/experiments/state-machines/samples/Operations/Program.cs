using Immutive.StateMachines;
using Operations;

var order = new Edit.Order(4, 50, new(5, new(2, 10), new(1, 5)));
var edited = new Edit.Order(5, 50, new(5, new(2, 10), new(5, 5)));
await Run("Edit", new StateMachine<Edit.Order, Edit.Change, Edit.SaveOrder>(order, Edit.Decide),
    input: new(4, 1, 5), invalid: new(4, 1, 6), reason: "order limit",
    expected: edited, effect: new(4, edited), safety: ReplaySafety.Idempotent, goal: Guarantee.SameOutcome);

var device = new StateMachine<Device.Station, Device.Release, Device.Dispense>(new(8), Device.Decide);
foreach (var safety in new[] { ReplaySafety.Deduplicated, ReplaySafety.None })
    await Run("Device", device, input: new(3, true), invalid: new(3, false), reason: "open guard",
        expected: new(5), effect: new(3), safety: safety, goal: Guarantee.AtMostOnce);
CheckHistoricalReceipt(device);

await Run("Import", new StateMachine<Import.Totals, Import.Batch, Import.Append>(new(3, 10), Import.Decide),
    input: new(3, 4, 5, 6), invalid: new(0, 4, 5, 6), reason: "wrong offset",
    expected: new(6, 25), effect: new(3, 15), safety: ReplaySafety.Deduplicated, goal: Guarantee.AtMostOnce);

var report = new StateMachine<Report.Catalog, Report.Inputs, Report.Publish>(new(6), Report.Decide);
await Run("Report", report,
    input: new(new(7, 4, 4), new(7, 4, 2)), invalid: new(new(7, 4, 3), new(7, 4, 2)),
    reason: "need source rows", expected: new(7), effect: new(7, 2), safety: ReplaySafety.Idempotent, goal: Guarantee.SameOutcome);

IntegratedExamples.CheckPopulations(report);

static void CheckHistoricalReceipt(StateMachine<Device.Station, Device.Release, Device.Dispense> device)
{
    var endpoint = new SimulatedEndpoint<Device.Dispense>(ReplaySafety.Deduplicated, false);
    var host = new DurableMachine<Device.Station, Device.Release, Device.Dispense>(
        device, "station/v1", new MemoryStore<Device.Station, Device.Release, Device.Dispense>(), endpoint);
    var first = host.Submit("A", device.Initial, new(3, true));
    if (first.Status != ExecutionStatus.Completed) throw new InvalidOperationException("A not complete");
    var current = host.Submit("B", first.State, new(3, true));
    if (current.Status != ExecutionStatus.Completed) throw new InvalidOperationException("B not complete");

    // A completed receipt describes its own request. Never install it as the latest snapshot.
    var historical = host.Resume("A");
    if (historical.Status != ExecutionStatus.Completed || historical.State.Stock != 5 ||
        current.State.Stock != 2 || endpoint.Calls != 2)
        throw new InvalidOperationException("Unexpected history or repeated dispatch");
    Console.WriteLine($"Device history A={historical.State.Stock}, current B={current.State.Stock}");
}

static async Task Run<S, I, E>(string name, StateMachine<S, I, E> machine, I input, I invalid,
    string reason, S expected, E effect, ReplaySafety safety, Guarantee goal)
    where S : notnull where I : notnull where E : notnull
{
    // The original per-ID API is a reference for the same business rule and simulated effects.
    var operation = new Operation<S, I, E>(machine, name + "/v1", IntegratedExamples.Bounds, goal);
    IntegratedExamples.ReconcileFromFile(name, operation, input, expected, effect);
    foreach (bool loseReply in new[] { false, true })
    {
        var store = new MemoryStore<S, I, E>();
        var endpoint = new SimulatedEndpoint<E>(safety, loseReply);
        DurableMachine<S, I, E> Open() => new(machine, name + "/v1", store, endpoint);
        var host = Open();

        var rejected = host.Submit("bad", machine.Initial, invalid);
        if (rejected.Status != ExecutionStatus.Rejected || rejected.Error != reason ||
            !Equals(rejected.State, machine.Initial) || store.Load("bad") != null || endpoint.Calls != 0)
            throw new InvalidOperationException($"Unexpected rejection in {name}");

        var first = host.Submit("job", machine.Initial, input);
        if (first.Status != (loseReply ? ExecutionStatus.Uncertain : ExecutionStatus.Completed) ||
            !Equals(first.State, loseReply ? machine.Initial : expected))
            throw new InvalidOperationException($"Unexpected first result in {name}");

        // Reconstruct the host from the same journal and endpoint after a lost reply.
        var restarted = Open();
        var result = loseReply ? restarted.Resume("job") : first;
        bool review = loseReply && safety == ReplaySafety.None;
        if (result.Status != (review ? ExecutionStatus.NeedsReview : ExecutionStatus.Completed) ||
            !Equals(result.State, review ? machine.Initial : expected) || !Equals(endpoint.Read("job"), effect))
            throw new InvalidOperationException($"Unexpected recovery in {name}");

        var duplicate = restarted.Submit("job", machine.Initial, input);
        if (duplicate.Status != result.Status || !Equals(duplicate.State, result.State) ||
            endpoint.Calls != (loseReply && !review ? 2 : 1) ||
            endpoint.Writes != (loseReply && safety == ReplaySafety.Idempotent ? 2 : 1))
            throw new InvalidOperationException($"Unexpected replay in {name}");

        await IntegratedExamples.RunAsync(name, operation, input, invalid, reason, safety, loseReply,
            first, result, effect, endpoint.Calls, endpoint.Writes);
        Console.WriteLine($"{name} ({safety}) sync=async {first.Status} -> {result.Status}, writes={endpoint.Writes}");
    }
}
