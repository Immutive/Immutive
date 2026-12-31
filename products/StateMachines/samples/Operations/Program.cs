using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Operations;

var order = new Edit.Order(4, 50, new(5, new(2, 10), new(1, 5)));
var edited = new Edit.Order(5, 50, new(5, new(2, 10), new(5, 5)));
await Run("Edit", new Transition<Edit.Order, Edit.Change, Edit.SaveOrder>(order, Edit.Decide),
    input: new(4, 1, 5), invalid: new(4, 1, 6), reason: "order limit",
    expected: edited, effect: new(4, edited), safety: ReplaySafety.Idempotent, goal: Guarantee.SameOutcome);

var device = new Transition<Device.Station, Device.Release, Device.Dispense>(new(8), Device.Decide);
foreach (var safety in new[] { ReplaySafety.Deduplicated, ReplaySafety.None })
    await Run("Device", device, input: new(3, true), invalid: new(3, false), reason: "open guard",
        expected: new(5), effect: new(3), safety: safety, goal: Guarantee.AtMostOnce);


await Run("Import", new Transition<Import.Totals, Import.Batch, Import.Append>(new(3, 10), Import.Decide),
    input: new(3, 4, 5, 6), invalid: new(0, 4, 5, 6), reason: "wrong offset",
    expected: new(6, 25), effect: new(3, 15), safety: ReplaySafety.Deduplicated, goal: Guarantee.AtMostOnce);

var report = new Transition<Report.Catalog, Report.Inputs, Report.Publish>(new(6), Report.Decide);
await Run("Report", report,
    input: new(new(1, 7, 4, 4), new(1, 7, 4, 2)), invalid: new(new(1, 7, 4, 3), new(1, 7, 4, 2)),
    reason: "need source rows", expected: new(7), effect: new(7, 2), safety: ReplaySafety.Idempotent, goal: Guarantee.SameOutcome);

IntegratedExamples.CheckPopulations(report);

static async Task Run<S, I, E>(string name, Transition<S, I, E> transition, I input, I invalid,
    string reason, S expected, E effect, ReplaySafety safety, Guarantee goal)
    where S : notnull where I : notnull where E : notnull
{
    var operation = transition.AsOperation(name + "/v1", IntegratedExamples.Bounds, goal);
    IntegratedExamples.ReconcileFromFile(name, operation, input, expected, effect);
    foreach (bool loseReply in new[] { false, true })
    {
        bool review = loseReply && safety == ReplaySafety.None;
        var first = loseReply ? ExecutionStatus.Uncertain : ExecutionStatus.Completed;
        var final = review ? ExecutionStatus.NeedsReview : ExecutionStatus.Completed;
        int calls = loseReply && !review ? 2 : 1;
        int writes = loseReply && safety == ReplaySafety.Idempotent ? 2 : 1;
        await IntegratedExamples.RunAsync(name, operation, input, invalid, reason, safety, loseReply,
            expected, effect, calls, writes);
        Console.WriteLine($"{name} ({safety}) sync=async {first} -> {final}, writes={writes}");
    }
}
