using Trial;
using Immutive.StateMachines.Verification;
using static Trial.ReportCommand;

var report = Samples.Reports;
var draft = report.Step(report.Initial, EditB).State;
var approved = report.Step(draft, Approve).State;
var plan = report.Step(approved, Publish);
if (!plan.Accepted || plan.Effect.Value != new PublishReport(Copy.B))
    throw new InvalidOperationException("Expected a plan for copy B");

Console.WriteLine($"Enabled: {string.Join(", ", report.Enabled(approved))}");
Console.WriteLine($"Proposed: {plan.State}, send {plan.Effect.Value}");
var graph = report.Explore(maxStates: 10);
var progress = graph.CanReachFromEveryState(s => s.Phase == Phase.Published);
if (progress.Verdict != Verdict.Satisfied) throw new InvalidOperationException("Publication unavailable");
Console.WriteLine($"Report: {graph.StateCount} states, {graph.TransitionCount} steps, AG EF Published: {progress.Verdict}");
Seating.Run();
Checks.Run(args.Contains("--measure"));
Boundary.Run();
