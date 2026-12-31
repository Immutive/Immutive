using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<int, int, int>;

if (args.Length != 1 || !File.Exists("disk-test"))
    throw new ArgumentException("Run through check.py");
const string path = "host.log";
const string resource = "station";
const int stock = 8;
string command = args[0];

static void Reject<T>(Func<IDisposable> open) where T : Exception
{
    IDisposable unexpected;
    try { unexpected = open(); }
    catch (T) { return; }
    unexpected.Dispose();
    throw new InvalidOperationException($"Expected {typeof(T).Name}");
}

switch (command)
{
    case "locked":
        Reject<IOException>(() => Journal.OpenFile(path, resource, stock));
        return;
    case "identity":
        // Counterexample to deriving the latest version from a single file.
        using (var stale = Journal.OpenFile("stale.log", resource, stock))
            if (stale.Current.Version != 1 || stale.Current.PendingRequestId != null)
                throw new InvalidOperationException("Expected an internally consistent, stale version.");
        Reject<FileNotFoundException>(() => Journal.OpenFile("absent.log", resource, stock));
        Reject<IOException>(() => Journal.CreateFile(path, resource, stock));
        Reject<InvalidDataException>(() => Journal.OpenFile(path, "other", stock));
        Reject<InvalidDataException>(() => Journal.OpenFile(path, resource, stock + 1));
        Reject<InvalidDataException>(() => OperationJournal<int, long, int>.OpenFile(path, resource, stock));
        return;
    case "damaged":
        Reject<InvalidDataException>(() => Journal.OpenFile("damaged.log", resource, stock));
        return;
}

using var journal = command is "before" or "after"
    ? Journal.CreateFile(path, resource, stock)
    : Journal.OpenFile(path, resource, stock);
var machine = new Transition<int, int, int>(stock, (s, amount) => amount > 0
    ? Decision.Accept(s - amount, amount)
    : Decision.Reject("Invalid quantity"), s => s >= 0);
var op = new Operation<int, int, int>(machine, "release/v1",
    new(TimeSpan.FromHours(1), TimeSpan.Zero, false), Guarantee.AtMostOnce);
var endpoint = new Device(command);
var host = op.Bind(journal, endpoint);
var key = new RequestKey(resource, "A");
Execution<int> receipt;
switch (command)
{
    case "before":
    case "after":
        host.Execute("A", 0, 3);
        throw new InvalidOperationException("The host should have been killed during dispatch.");
    case "review":
        if (host.Execute("B", 0, 3).Status != Busy) throw new InvalidOperationException("B before review");
        receipt = host.Resume("A");
        if (host.Execute("B", 0, 3).Status != Busy) throw new InvalidOperationException("B during review");
        break;
    case "resolve":
    case "history":
        // External evidence is held by the receiver. No host inference from an absent reply.
        var proof = File.Exists("blocked-A")
            ? new ResolutionEvidence(key, 0, Resolution.NotAppliedAndFenced, "receiver-fence-A")
            : File.ReadAllText("effects").StartsWith('A')
                ? new ResolutionEvidence(key, 0, Resolution.Applied, "receiver-receipt-A")
                : throw new InvalidOperationException("No evidence");
        if (host.Resolve(proof with { Version = 1 }).Status != Conflict ||
            host.Resolve(proof with { Key = new("other", "A") }).Status != Conflict)
            throw new InvalidOperationException("Mismatched review target");
        receipt = host.Resolve(proof);
        if (host.Resolve(proof with { Reference = "other-reference" }).Status != Conflict ||
            host.Execute("A", 0, 3).Status != receipt.Status || host.Resume("A").Status != receipt.Status)
            throw new InvalidOperationException("Repeated receipt");
        if (command == "history" && File.Exists("blocked-A"))
        {
            // Simulate a delayed original delivery, independently of the host.
            if (endpoint.Apply(key, 3, default) == EffectOutcome.Confirmed)
                throw new InvalidOperationException("Late arrival escaped fence");
        }
        break;
    case "next":
        // Even a fenced negative resolution advanced the version.
        if (host.Execute("B", 0, 3).Status != Conflict) throw new InvalidOperationException("Stale source");
        receipt = await host.ExecuteAsync("B", 1, 3);
        break;
    default:
        throw new ArgumentException(command);
}
var current = host.Current;
Console.WriteLine($"{receipt.Status} {receipt.State} {current.Version} {current.State} {current.PendingRequestId ?? "-"}");

// This device has no automatic deduplication. Every unblocked delivery writes again.
sealed class Device(string command) : IReceiver<int>
{
    public ReceiverContract Contract => new(ReplaySafety.None);

    public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token)
    {
        if (key.ResourceId != "station" || effect != 3) throw new InvalidOperationException("Wrong payload");
        File.AppendAllText("calls", key.RequestId);
        if (command == "before") Pause();
        if (key.RequestId == "A" && File.Exists("blocked-A")) return EffectOutcome.Unknown;
        File.AppendAllText("effects", key.RequestId);
        if (command == "after") Pause();
        return EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token) =>
        new(Apply(key, effect, token));

    private static void Pause()
    {
        File.WriteAllText("paused", "");
        Thread.Sleep(Timeout.Infinite);
    }
}
