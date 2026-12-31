using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;
using Group = Immutive.StateMachines.Recovery.IndependentGroup<int, int, int>;

if (args.Length != 1 || !File.Exists("group-test")) throw new ArgumentException("Run through check.py");
const string data = "group.db", witness = "protected.db";
var initial = new Dictionary<string, int> { ["L"] = 10, ["R"] = 20 };
var operation = new Operation<int, int, int>(
    new(10, (stock, qty) => Decision.Accept(stock - qty, qty), stock => stock >= 0),
    "release/v1", new(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);
string command = args[0];
var port = new Device(command);
Group Open() => Group.Open(data, witness, initial, operation, port);
if (command == "stale")
{
    try { using var unexpected = Open(); }
    catch (InvalidDataException) { return; }
    throw new InvalidOperationException("Accepted an old journal or witness");
}

using var group = command == "create" ? Group.Create(data, witness, initial, operation, port) : Open();
var left = group.For("L");
var right = group.For("R");
var first = new Submission<int>[] { new("L", "same", 0, 2), new("R", "same", 0, 3) };
static void Check(bool ok)
{
    if (!ok) throw new InvalidOperationException("Unexpected group recovery");
}

string Snapshot(string resource)
{
    var current = group.For(resource).Current;
    var pending = group.Pending(resource);
    Check(current.PendingRequestId == pending?.Key.RequestId);
    if (pending is { } plan)
        Check(plan.Key == new RequestKey(resource, "same") && plan.Input == (resource == "L" ? 2 : 3));
    return $"{current.Version}/{current.State}/{pending?.Status.ToString() ?? "-"}";
}

void Inspect() => Console.WriteLine($"{Snapshot("L")} {Snapshot("R")}");

switch (command)
{
    case "create":
        return;
    case "inspect":
        break;
    case "recover":
        Inspect();
        if (left.Current.Version == 0 && group.Pending("L") == null)
        {
            Check(left.Resume("same").Status == NotFound && right.Resume("same").Status == NotFound);
            Check(group.Execute(first).All(r => r.Status == Completed));
        }
        foreach (var id in initial.Keys)
        {
            var host = group.For(id);
            if (group.Pending(id) is not { } plan) continue;
            Check(host.Execute("next", 0, 1).Status == Busy);
            Check(host.Resume("same").Status == NeedsReview);
            Check(host.Execute("next", 0, 1).Status == Busy);
            var proof = Device.Reconcile(plan.Key);
            Check(host.Resolve(proof).Status == (proof.Outcome == Resolution.Applied ? Completed : NotApplied));
        }
        break;
    case "next":
        Check(group.Execute(new("L", "next", 1, 1), new("R", "next", 1, 1)).All(r => r.Status == Completed));
        break;
    case "history":
        var old = group.Execute(first);
        for (int i = 0; i < first.Length; i++)
        {
            var row = first[i];
            var app = group.For(row.ResourceId);
            var outcome = Device.Blocked(row.ResourceId) ? NotApplied : Completed;
            Check(old[i].Status == outcome && old[i].State == app.Current.State + 1);
            Check(app.Resume("same").Status == outcome && app.Execute("late", 0, 1).Status == Conflict);
        }
        break;
    case "independent":
        Check(right.Resume("same").Status == NeedsReview);
        var more = group.Execute(new("L", "next", 1, 1), new("R", "next", 0, 1));
        Check(more[0].Status == Completed && more[1].Status == Busy);
        break;
    case "review-R":
        Check(right.Resume("same").Status == NeedsReview);
        break;
    default:
        bool committed = false;
        IndexedFaults.OnPhase = phase =>
        {
            if (phase == "batch-intent-ready")
                Check(group.Pending("L") == null && group.Pending("R") == null);
            if (phase == "batch-final-ready")
                Check(left.Current.Version == 0 && right.Current.Version == 0 &&
                    group.Pending("L")?.Status == Uncertain && group.Pending("R")?.Status == Uncertain);
            if (phase == "batch-intent-committed") port.Admitted = true;
            if (phase == "batch-final-committed") committed = true;
            var target = phase is "head-changed" or "witness-changed"
                ? (port.Admitted ? "final-" : "intent-") + phase : phase;
            if (target == command || (committed && command == "mixed-committed")) Device.Pause();
        };
        var results = group.Execute(first);
        File.WriteAllText("returned", "1");
        Check(committed && command == "mixed" && results[0].Status == Completed && results[1].Status == Uncertain);
        break;
}
Inspect();

sealed class Device(string command) : IReceiver<int>
{
    public bool Admitted { get; set; }
    public ReceiverContract Contract => new(ReplaySafety.None);

    public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token)
    {
        if (key.RequestId == "same" && command != "recover" && !Admitted)
            throw new InvalidOperationException("Dispatch before durable admission");
        string id = key.ResourceId;
        bool first = key.RequestId == "same";
        if (effect != (first ? (id == "L" ? 2 : 3) : 1)) throw new InvalidOperationException("Wrong quantity");
        var marker = first ? id : id.ToLowerInvariant();
        if (command == "before-R" && id == "R") Pause();
        File.AppendAllText("calls", marker);
        if (first && Blocked(id)) return EffectOutcome.Unknown;
        File.AppendAllText("device", marker);
        if (command == "applied-" + id) Pause();
        return id == "R" && command is "mixed" or "mixed-committed" ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token) =>
        new(Apply(key, effect, token));

    public static bool Blocked(string id) => File.Exists("block-" + id);
    public static ResolutionEvidence Reconcile(RequestKey key)
    {
        // The original synchronous host was killed. Block every late delivery before attesting non-application.
        if (File.Exists("device") && File.ReadAllText("device").Contains(key.ResourceId, StringComparison.Ordinal))
            return new(key, 0, Resolution.Applied, "receipt/" + key.ResourceId);
        File.WriteAllText("block-" + key.ResourceId, "1");
        return new(key, 0, Resolution.NotAppliedAndFenced, "block/" + key.ResourceId);
    }

    public static void Pause()
    {
        File.WriteAllText("paused", "1");
        Thread.Sleep(Timeout.Infinite);
    }
}
