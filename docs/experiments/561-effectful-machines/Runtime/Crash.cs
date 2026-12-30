using Immutive.StateMachines;
using static Trial.ReportCommand;
using Journal = Immutive.StateMachines.OperationJournal<Trial.Document, Trial.ReportCommand, Trial.Intent<Trial.PublishReport>>;

namespace Trial;

// Only crash.py invokes these modes, in an isolated temporary working directory.
static class Crash
{
    const string PathName = "report.journal";
    const string Receipt = "publisher.receipt";

    internal static void Worker(bool resume)
    {
        var report = Samples.Reports;
        using var journal = resume ? Journal.OpenFile(PathName, "item", report.Initial)
                                   : Journal.CreateFile(PathName, "item", report.Initial);
        var runner = report.Bind("report/v1", journal, new Publisher());
        if (!resume)
        {
            runner.Execute("edit", 0, EditB);
            runner.Execute("approve", 1, Approve);
            runner.Execute("publish", 2, Publish);
            throw new Exception("Expected the receiver to block.");
        }
        // The first worker was killed with the receiver's side effect durable, before confirmation.
        if (runner.Current.State != new Document(Phase.Approved, Copy.B) ||
            runner.Resume("publish").Status != ExecutionStatus.NeedsReview ||
            File.ReadAllText(Receipt) != "item/publish/B")
            throw new Exception("Wrong recovered plan or receipt.");
        // A single local test worker wrote a durable receipt and no worker remains in flight.
        var evidence = new ResolutionEvidence(new("item","publish"), 2, Resolution.Applied, Receipt);
        if (runner.Resolve(evidence).Status != ExecutionStatus.Completed ||
            runner.Current.State != new Document(Phase.Published, Copy.B) ||
            runner.Execute("publish", 2, Publish).Status != ExecutionStatus.Completed)
            throw new Exception("Evidence or historical result not retained.");
        Console.WriteLine("Recovered B by receipt, without resending.");
    }

    private sealed class Publisher : IReceiver<PublishReport>
    {
        public ReceiverContract Contract => default;
        public EffectOutcome Apply(RequestKey key, PublishReport report, CancellationToken token)
        {
            // CreateNew also makes a second physical attempt fail the test.
            using (var file = new FileStream(Receipt, FileMode.CreateNew, FileAccess.Write))
            {
                file.Write(System.Text.Encoding.UTF8.GetBytes($"{key.ResourceId}/{key.RequestId}/{report.Copy}"));
                file.Flush(true);
            }
            Console.WriteLine("Durable");
            Console.Out.Flush();
            Thread.Sleep(TimeSpan.FromSeconds(20));
            throw new TimeoutException("Parent did not stop the test worker.");
        }
    }
}
