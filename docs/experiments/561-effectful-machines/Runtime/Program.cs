using Trial;
using Immutive.StateMachines;
using static Trial.ReportCommand;
using static Immutive.StateMachines.ExecutionStatus;
using Journal = Immutive.StateMachines.OperationJournal<Trial.Document, Trial.ReportCommand, Trial.Intent<Trial.PublishReport>>;

if (args is ["--crash-worker"] or ["--recover-worker"])
{
    Crash.Worker(args[0] == "--recover-worker");
    return;
}

using var journal = new Journal("report-1", Samples.Reports.Initial);
var receiver = new Publisher();
var runner = Samples.Reports.Bind("report/v1", journal, receiver);
if (runner.Execute("edit", 0, EditB).Status != Completed ||
    runner.Execute("approval", 1, Approve).Status != Completed ||
    receiver.Publications.Count != 0) throw new Exception("Unexpected publication");

var result = await runner.ExecuteAsync("publish", 2, Publish);
if (result.Status != Completed || runner.Current.State.Phase != Phase.Published ||
    !receiver.Publications.SequenceEqual([new PublishReport(Copy.B)]))
    throw new Exception("Not confirmed");
Console.WriteLine("One confirmed publication of B, no calls for edit and approval.");

await Interleavings.Run();
Recovery.Run();

sealed class Publisher : IReceiver<PublishReport>
{
    public ReceiverContract Contract => new(ReplaySafety.None);
    public readonly List<PublishReport> Publications = [];
    public EffectOutcome Apply(RequestKey key, PublishReport effect, CancellationToken token)
    {
        Publications.Add(effect); // Simulated durable receiver.
        return EffectOutcome.Confirmed;
    }
}
