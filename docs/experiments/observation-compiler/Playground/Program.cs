using static OrdersIndex;
if (args is ["--decisions", var output]) { DecisionDemo.Write(output); return; }
if (args.Contains("--evidence"))
{
    Box.Check();
    EvidenceChecks.Run();
    DecisionCases.Run();
    TrackChecks.Run();
    EditDistanceChecks.Run();
    if (args.Contains("--bench")) EvidenceMeasure.Run();
    return;
}
if (args is ["--demo", var file]) { Demo.Write(file); return; }
var plan = new Plan<Order>(Rules, count: [Large, Late, One], first: [Both]);
var state = plan.Capture([new(12_000, 2, false), new(5000, 2, false)]);
Console.WriteLine($"{plan.Explain(Both)} = {state.Count(Both)}, first={state.First(Both)}");
Console.WriteLine($"After payment: {state.Set(0, state[0] with { Paid = true }).Count(Both)}");

// Ask for less. Neither the intersection nor its count was stored.
var book = new Plan<Order>(Rules, count: [Large, Late], first: [Late], trackGroups: true);
var rows = book.Capture([
    new(12_000, 2, false), new(5_000, 0, false), new(12_000, 0, false),
    new(5_000, 2, false), new(12_000, 0, false), new(5_000, 0, false)]);
var question = book.Compare(Both, Large, Late);
Console.WriteLine($"Possible counts: {question.Range(rows.Detach())}");
Console.WriteLine($"Exact: {rows.Ask(book.Prepare(Both))}");
foreach (int k in new[] { 1, 2, 3 })
    Console.WriteLine($"At least {k}? {rows.AtLeast(question, k)}");

Checks.Run();
if (args.Contains("--bench")) Measure.Run();
