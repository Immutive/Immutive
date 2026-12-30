using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using Trial;
using Usage;
using static Immutive.StateMachines.ExecutionStatus;

var machine = Workflows.Reports;
var edit = new Edit("B");
var approve = new Approve();
var publish = new Publish("社内");
var publisher = new Publisher();

// Plan one step from an approved snapshot. No receiver is bound to the definition.
var approved = new Report(Phase.Approved, "B");
var plan = machine.Step(approved, publish);
if (!plan.Accepted || plan.Effect.Kind != IntentKind.Send ||
    plan.Effect.Value != new Publication("社内", "B") || publisher.Ledger.Count != 0)
    throw new Exception("Wrong plan.");
Console.WriteLine($"Plan: {plan.State.Phase}, {plan.Effect.Value}. Calls: {publisher.Ledger.Count}.");

// Start a fresh resource. Only the runner can advance the confirmed snapshot.
using var journal = new OperationJournal<Report, ReportInput, Intent<Publication>>("report-7", machine.Initial);
var run = machine.Bind("reports/v1", journal, publisher);
if (run.Execute("edit", 0, edit).Status != Completed ||
    run.Execute("approve", 1, approve).Status != Completed ||
    run.Current.State != approved || publisher.Ledger.Count != 0)
    throw new Exception("Expected an approved local revision.");
var result = await run.ExecuteAsync("publish", 2, publish);
if (result.Status != Completed || run.Current.State != plan.State || run.Current.Version != 3 ||
    !publisher.Ledger.SequenceEqual([(new RequestKey("report-7", "publish"), plan.Effect.Value)]))
    throw new Exception("Wrong confirmation.");
Console.WriteLine($"Confirmed: {run.Current.State.Phase}, version {run.Current.Version}. Calls: {publisher.Ledger.Count}.");

// Compile returns the existing Step implementation. The checker gets no journal or receiver.
var rules = machine.Compile();
var checks = Properties.Check(rules);
if (checks.Safety.Verdict != Verdict.Satisfied || checks.Progress.Verdict != Verdict.Satisfied ||
    checks.States != 6 || checks.Steps != 18 || publisher.Ledger.Count != 1)
    throw new Exception("Unexpected verification result.");
Console.WriteLine($"Model: {checks.States} states, {checks.Steps} steps. Safety: {checks.Safety.Verdict}. Publication path: {checks.Progress.Verdict}.");

await Controls.LostReply(machine);
Controls.Counterexample(rules);
