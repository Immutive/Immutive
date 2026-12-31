using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<int, int, int>;
using static Immutive.StateMachines.Decision;

var transition = new Transition<int, int, int>(8, (stock, count) => count > 0
    ? Accept(stock - count, count)
    : Reject("Use a positive quantity."), stock => stock >= 0);
var release = transition.AsOperation("release/v1");

var device = new SimulatedDevice();
var folder = Directory.CreateTempSubdirectory();
var path = Path.Combine(folder.FullName, "station.log");
try
{
    using (var journal = Journal.CreateFile(path, "station", transition.Initial))
    {
        var app = release.Bind(journal, device);
        Console.WriteLine(app.Execute("A", 0, 3).Status);
    }

    // The device has its own records and survives closing the host.
    using (var journal = Journal.OpenFile(path, "station", transition.Initial))
    {
        var app = release.Bind(journal, device);
        if (journal.Pending is not { } plan) return;
        var review = app.RequestReview(plan.Key, plan.Version);
        Console.WriteLine(review.Status);
        if (review.Status != ExecutionStatus.NeedsReview) return;
        var proof = device.CheckReceipt(plan.Key, plan.Version, plan.Effect);
        if (proof is null) return;
        var result = app.Resolve(proof);
        Console.WriteLine($"{result.Status} stock={app.Current.State}");
        if (result.Status != ExecutionStatus.Completed) return;
        var next = app.Execute("B", app.Current.Version, 1);
        Console.WriteLine($"{next.Status} stock={app.Current.State} writes={device.Writes}");
    }
}
finally
{
    // Only this demo deletes its disposable data.
    folder.Delete(recursive: true);
}

sealed class SimulatedDevice : IReceiver<int>
{
    private readonly List<(RequestKey Key, int Quantity)> dispensed = [];
    public int Writes => dispensed.Count;
    public ReceiverContract Contract => new(ReplaySafety.None);

    public EffectOutcome Apply(RequestKey key, int quantity, CancellationToken token)
    {
        dispensed.Add((key, quantity));
        return Writes == 1 ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }

    // Each call finishes synchronously, with no delayed deliveries in this simulation.
    public ResolutionEvidence? CheckReceipt(RequestKey key, long version, int quantity) =>
        dispensed.Count(row => row.Key == key) == 1 && dispensed.Contains((key, quantity))
            ? new(key, version, Resolution.Applied, "station/receipt/" + key.RequestId)
            : null;
}
