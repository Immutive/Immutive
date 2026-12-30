using Usage;
using Trial;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.ExecutionStatus;
using Journal = Immutive.StateMachines.OperationJournal<Usage.Report,Usage.ReportInput,Trial.Intent<Usage.Publication>>;

var report = Workflows.Reports;
var edited = report.Step(report.Initial, new Edit("月次報告"));
var approved = report.Step(edited.State, new Approve());
var plan = report.Step(approved.State, new Publish("社内"));
Console.WriteLine($"Plan: {plan.Effect.Value}");

var graph = report.Explore([new Edit("A"), new Edit("B"), new Approve(), new Publish("社内")], maxStates: 6);
if (graph.CanReachFromEveryState(s => s.Phase == Phase.Published).Verdict != Verdict.Satisfied)
    throw new Exception("Publication path missing.");

var folder = Directory.CreateTempSubdirectory();
var path = Path.Combine(folder.FullName, "journal");
var endpoint = new Endpoint();
var publish = new Publish("運営チーム");
var expected = new Publication(publish.Destination, "実際の文面 42");
try
{
    using (var file = Journal.CreateFile(path, "report", report.Initial))
    {
        var run = report.Bind("report/v2", file, endpoint);
        if (run.Execute("edit", 0, new Edit(expected.Content)).Status != Completed ||
            run.Execute("approve", 1, new Approve()).Status != Completed ||
            run.Execute("edit2", 2, new Edit("   ")).Status != Rejected ||
            run.Execute("bad", 2, new Publish("")).Status != Rejected ||
            (await run.ExecuteAsync("publish", 2, publish)).Status != Uncertain)
            throw new Exception("Unexpected admission.");
    }
    using var reopened = Journal.OpenFile(path, "report", report.Initial);
    var runner = report.Bind("report/v2", reopened, endpoint);
    if (runner.Execute("publish", 2, new Publish("別の宛先")).Status != Conflict ||
        runner.Resume("publish").Status != NeedsReview ||
        reopened.Pending is not { } pending || pending.Input != publish || pending.Effect.Value != expected ||
        runner.Current.State.Phase != Phase.Approved || !endpoint.Ledger.SequenceEqual([expected]))
        throw new Exception("Input, plan or outcome changed during restart.");
    var receipt = runner.Resolve(new(pending.Key, pending.Version, Resolution.Applied, "simulated-ledger-1"));
    if (receipt.Status != Completed || receipt.State.Content != expected.Content ||
        runner.Execute("publish", 2, publish).Status != Completed || endpoint.Ledger.Count != 1)
        throw new Exception("Invalid resolution.");
    Console.WriteLine("Typed input, plan and receipt survived restart; changed destination conflicted.");
}
finally { File.Delete(path); folder.Delete(); }
Checks.Run();

sealed class Endpoint : IReceiver<Publication>
{
    public ReceiverContract Contract => default;
    public List<Publication> Ledger { get; } = [];
    public EffectOutcome Apply(RequestKey key, Publication effect, CancellationToken token)
    {
        Ledger.Add(effect);
        return EffectOutcome.Unknown;
    }
}
