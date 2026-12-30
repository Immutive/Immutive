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
    ResolutionEvidence proof;
    using (var reopened = Journal.OpenFile(path, "report", report.Initial))
    {
        var runner = report.Bind("report/v2", reopened, endpoint);
        if (runner.Execute("publish", 2, new Publish("別の宛先")).Status != Conflict ||
            runner.Resume("publish").Status != NeedsReview ||
            reopened.Pending is not { } pending || pending.Input != publish || pending.Effect.Value != expected ||
            runner.Current.State.Phase != Phase.Approved || pending.Key != new RequestKey("report", "publish") ||
            !endpoint.Ledger.SequenceEqual([(pending.Key, expected)]))
            throw new Exception("Input, plan or outcome changed during restart.");
        // This test's only receiver applied this exact key. No requests are still in flight.
        proof = new(pending.Key, pending.Version, Resolution.Applied, "simulated-ledger-1");
        if (runner.Resolve(proof).Status != Completed)
            throw new Exception("Invalid resolution.");
    }
    using var last = Journal.OpenFile(path, "report", report.Initial);
    var recovered = report.Bind("report/v2", last, endpoint);
    if (last.FindResolution("publish") != proof || last.Pending != null || recovered.Current.Version != 3 ||
        recovered.Current.State != new Report(Phase.Published, expected.Content) ||
        recovered.Execute("publish", 2, publish).Status != Completed ||
        recovered.Execute("publish", 2, new Publish("別の宛先")).Status != Conflict ||
        endpoint.Ledger.Count != 1)
        throw new Exception("Receipt or key lost.");
    Console.WriteLine("Typed input, plan and receipt survived restart; changed destination conflicted.");
}
finally { File.Delete(path); folder.Delete(); }
Checks.Run(args.Contains("--measure"));
DeviceRecovery.Run();

sealed class Endpoint : IReceiver<Publication>
{
    public ReceiverContract Contract => default;
    public List<(RequestKey, Publication)> Ledger { get; } = [];
    public EffectOutcome Apply(RequestKey key, Publication effect, CancellationToken token)
    {
        Ledger.Add((key, effect));
        return EffectOutcome.Unknown;
    }
}
