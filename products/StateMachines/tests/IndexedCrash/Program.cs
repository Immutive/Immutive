using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<int, int, int>;

if (args.Length != 1 || !File.Exists("crash-test")) throw new ArgumentException("Run through check.py");
string command = args[0];
const string data = "data.db", witness = "witness.db", station = "station";
const int initial = 8;

static Journal Open() => Journal.OpenIndexed(data, witness, station, initial);
if (command is "locked" or "stale")
{
    try { using var unexpected = Open(); }
    catch (IOException) when (command == "locked") { return; }
    catch (InvalidDataException) when (command == "stale") { return; }
    throw new InvalidOperationException($"Unexpected successful open for {command}");
}

using var journal = command == "create" ? Journal.CreateIndexed(data, witness, station, initial) : Open();
var operation = new Operation<int, int, int>(
    new(initial, (s, quantity) => Decision.Accept(s - quantity, quantity), s => s >= 0),
    "station/v1", new(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);
var app = operation.Bind(journal, new Device(command));
var key = new RequestKey(station, "A");
var proof = File.Exists("fenced")
    ? new ResolutionEvidence(key, 0, Resolution.NotAppliedAndFenced, "device/block/A")
    : new ResolutionEvidence(key, 0, Resolution.Applied, "device/receipt/A");
switch (command)
{
    case "create":
        return;
    case "broken-receipt":
        try { app.Resume("A"); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Broken receipt accepted");
    case "inspect":
        break;
    case "admit":
        if (app.Resume("A").Status != NotFound || app.Execute("A", 0, 3).Status != Completed)
            throw new InvalidOperationException("Rolled-back admission left a receipt.");
        break;
    case "lost":
    case "fork":
        if (app.Execute(command == "lost" ? "A" : "X", 0, 3).Status != Uncertain)
            throw new InvalidOperationException("Expected a lost reply.");
        break;
    case "review":
        if (app.Execute("B", 0, 3).Status != Busy || app.Resume("A").Status != NeedsReview ||
            app.Execute("B", 0, 3).Status != Busy)
            throw new InvalidOperationException("Uncertain outcome must block new work.");
        break;
    case "resolve":
        // Only this synchronous simulated receiver can establish a definitive negative this way.
        bool applied = File.Exists("device") && File.ReadAllText("device") == "A";
        if (applied != (proof.Outcome == Resolution.Applied) ||
            app.Resolve(proof).Status != (applied ? Completed : NotApplied))
            throw new InvalidOperationException("Evidence mismatch.");
        break;
    case "next":
    case "restore-value":
        int units = command == "next" ? 3 : -3;
        if (app.Execute("B", 0, units).Status != Conflict ||
            (await app.ExecuteAsync("B", 1, units)).Status != Completed)
            throw new InvalidOperationException("Expected B from version 1.");
        break;
    case "history":
        var first = app.Resume("A");
        bool fenced = proof.Outcome == Resolution.NotAppliedAndFenced;
        if (first.Status != (fenced ? NotApplied : Completed) || first.State != (fenced ? 8 : 5) ||
            app.Execute("A", 0, 3).Status != first.Status || app.Execute("A", 0, 4).Status != Conflict ||
            app.Execute("C", 0, 3).Status != Conflict || app.Resume("B").Status != Completed)
            throw new InvalidOperationException("Old request changed state or identity.");
        if (File.Exists("reviewed") && (journal.FindResolution("A") != proof ||
            app.Resolve(proof).Status != first.Status))
            throw new InvalidOperationException("Stale resolution was not idempotent.");
        break;
    case "rolled-back":
        if (app.Resume("B").Status != NotFound) throw new InvalidOperationException("Expected B to be lost.");
        break;
    default:
        IndexedFaults.OnPhase = phase =>
        {
            // The head and witness change in both transactions. Cut these after dispatch.
            if (phase == command && (phase is not ("head-changed" or "witness-changed") ||
                File.Exists("device"))) Device.Pause();
        };
        if (app.Execute("A", 0, 3).Status == Uncertain) app.Resume("A");
        throw new InvalidOperationException($"Missed interruption at {command}");
}
var current = app.Current;
Console.WriteLine($"{current.Version} {current.State} {current.PendingRequestId ?? "-"} {journal.Pending?.Status.ToString() ?? "-"}");

sealed class Device(string command) : IReceiver<int>
{
    public ReceiverContract Contract => new(ReplaySafety.None);
    public EffectOutcome Apply(RequestKey key, int quantity, CancellationToken token)
    {
        if (key.ResourceId != "station" || Math.Abs(quantity) != 3)
            throw new InvalidOperationException("Wrong effect.");
        File.AppendAllText("calls", key.RequestId);
        if (key.RequestId == "A" && File.Exists("fenced")) return EffectOutcome.Unknown;
        File.AppendAllText("device", key.RequestId);
        if (command == "device-applied") Pause();
        return command is "lost" or "fork" or "review-ready" or "review-committed"
            ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int quantity, CancellationToken token) =>
        new(Apply(key, quantity, token));

    public static void Pause()
    {
        File.WriteAllText("paused", "");
        Thread.Sleep(Timeout.Infinite);
    }
}
