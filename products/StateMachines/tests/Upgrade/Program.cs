using System.Runtime.CompilerServices;
using Immutive.StateMachines;
#if LEGACY
using Rule = Immutive.StateMachines.StateMachine<int, int, int>;
#else
using Rule = Immutive.StateMachines.Transition<int, int, int>;
#endif
#if LEGACY || RC4
using static Immutive.StateMachines.ExecutionStatus;
using Journal = Immutive.StateMachines.OperationJournal<int, int, int>;
using WrongModel = Immutive.StateMachines.OperationJournal<int, long, int>;
#else
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<int, int, int>;
using WrongModel = Immutive.StateMachines.Recovery.OperationJournal<int, long, int>;
#endif

const string resource = "counter";
const int initial = 10;
const string priorEffects = "A+1;B+2;C+3;";
var rule = new Rule(initial,
    (state, amount) => Add(state + amount, amount), state => state >= 0);
var operation = new Operation<int, int, int>(rule, "add/v1");

if (args.Length == 0)
{
    // The frozen host journal comes from beta. The simulated receiver independently
    // confirms that C took effect even though its response never reached the host.
    var temp = Directory.CreateTempSubdirectory();
    try
    {
        string encoded = File.ReadAllText(Path.Join(AppContext.BaseDirectory, "beta1.log.b64"));
        File.WriteAllBytes(Path.Join(temp.FullName, "host.log"), Convert.FromBase64String(encoded));
        File.WriteAllText(Path.Join(temp.FullName, "receiver.txt"), priorEffects);
        Run(temp.FullName, indexed: false, write: false);
    }
    finally { temp.Delete(recursive: true); }
}
else if (args is ["write" or "read", "file" or "indexed", var directory])
    Run(directory, args[1] == "indexed", args[0] == "write");
else
    throw new ArgumentException("Usage: Upgrade [write|read file|indexed <directory>]");

#if LEGACY || RC4
static Decision<int, int> Add(int state, int amount) => Decision<int, int>.Accept(state, amount);
static Decision<int, int> Limit() => Decision<int, int>.Reject("limit");
#else
static Decision<int, int> Add(int state, int amount) => Decision.Accept(state, amount);
static Decision<int, int> Limit() => Decision.Reject("limit");
#endif

void Run(string directory, bool indexed, bool write)
{
    string path = Path.Join(directory, indexed ? "host.db" : "host.log");
    string witness = Path.Join(directory, "witness.db");
    string effects = Path.Join(directory, "receiver.txt");
    var device = new Device(effects);
    Journal Open() => indexed ? Journal.OpenIndexed(path, witness, resource, initial)
                              : Journal.OpenFile(path, resource, initial);
    if (write)
    {
        Directory.CreateDirectory(directory);
        if (Directory.EnumerateFileSystemEntries(directory).Any())
            throw new IOException("Write requires an empty directory.");
        using var journal = indexed ? Journal.CreateIndexed(path, witness, resource, initial)
                                    : Journal.CreateFile(path, resource, initial);
        var host = operation.Bind(journal, device, device);
        Check(host.Execute("A", 0, 1).Status == Completed);
        Check(host.Execute("B", 1, 2).Status == Completed);
        Check(host.Execute("C", 2, 3).Status == Uncertain);
        Check(host.Current == new ResourceSnapshot<int>(2, 13, "C"));
        Check(File.ReadAllText(effects) == priorEffects);
        Console.WriteLine("Written: A and B confirmed, C applied with lost reply.");
        return;
    }

    try
    {
        using var unexpected = indexed ? WrongModel.OpenIndexed(path, witness, resource, initial)
                                       : WrongModel.OpenFile(path, resource, initial);
        throw new InvalidOperationException("Accepted an incompatible input type.");
    }
    catch (InvalidDataException) { }

    var scaled = new Rule(initial,
        (state, amount) => Add(state + amount, 2 * amount), state => state >= 0);
    var updated = new Operation<int, int, int>(scaled, "scaled/v2");
    var proof = new ResolutionEvidence(new(resource, "C"), 2, Resolution.Applied, "receiver/C");
    using (var journal = Open())
    {
        var pending = journal.Pending;
        Check(pending is { Status: Uncertain, Version: 2, Before: 13, After: 16, Input: 3, Effect: 3 } &&
              pending.Value.Key == proof.Key && pending.Value.Started == DateTimeOffset.UnixEpoch);

        // Compare on the isolated copy without resuming or sending the pending request.
        var saved = pending ?? throw new InvalidDataException("Expected a pending request.");
        var limit = new Rule(initial,
            (state, amount) => amount > 2 ? Limit()
                                         : Add(state + amount, amount));
        bool MatchesPlan(Rule candidate)
        {
            var plan = candidate.Step(saved.Before, saved.Input);
#if LEGACY
            return plan.Accepted && plan.State == saved.After && plan.Effect == saved.Effect;
#else
            return plan.Accepted && plan.State == saved.After && plan.Commands is [var effect] && effect == saved.Effect;
#endif
        }
        Check(MatchesPlan(rule) && !MatchesPlan(limit) && !MatchesPlan(scaled));
        Check(limit.Step(saved.Before, saved.Input) is { Accepted: false, State: 13 });
#if LEGACY
        Check(scaled.Step(saved.Before, saved.Input) is { Accepted: true, State: 16, Effect: 6 });
#else
        Check(scaled.Step(saved.Before, saved.Input) is { Accepted: true, State: 16, Commands: [6] });
#endif
        Check(journal.Pending == pending && device.Calls == 0);

        var incompatible = new Operation<int, int, int>(rule, "add/v2").Bind(journal, device, device);
        Check(updated.Bind(journal, device, device).Resume("C").Status == Conflict);
        Check(incompatible.Resume("A").Status == Conflict && incompatible.Resume("C").Status == Conflict);
        Check(journal.Pending == pending);

        var host = operation.Bind(journal, device, device);
        Check(host.Resume("A") is { Status: Completed, State: 11 });
        Check(host.Execute("B", 1, 2) is { Status: Completed, State: 13 });
        Check(host.Current == new ResourceSnapshot<int>(2, 13, "C"));
        Check(host.Execute("D", 2, 4).Status == Busy);
        Check(host.Resume("C").Status == NeedsReview);
        Check(host.Resolve(proof with { Version = 1 }).Status == Conflict);
        Check(incompatible.Resolve(proof).Status == Conflict);
        Check(device.Calls == 0 && File.ReadAllText(effects) == priorEffects);
        Check(host.Resolve(proof) is { Status: Completed, State: 16 });
        Check(host.Current == new ResourceSnapshot<int>(3, 16, null));
        Check(host.Execute("D", 2, 4).Status == Conflict && device.Calls == 0);
        Check(host.Execute("D", 3, 4) is { Status: Completed, State: 20 });
    }

    using (var journal = Open())
    {
        var host = operation.Bind(journal, device, device);
        Check(journal.FindResolution("C") == proof);
        Check(host.Resolve(proof) is { Status: Completed, State: 16 });
        Check(host.Resume("A") is { Status: Completed, State: 11 });
        Check(host.Current == new ResourceSnapshot<int>(4, 20, null));
        Check(device.Calls == 1 && File.ReadAllText(effects) == priorEffects + "D+4;");

        // Only new work uses the new definition. Past receipts still belong to the old one.
        var current = updated.Bind(journal, device, device);
        Check(current.Resume("C").Status == Conflict);
        Check(current.Execute("E", 4, 5) is { Status: Completed, State: 25 });
    }
    using (var journal = Open())
    {
        var old = operation.Bind(journal, device, device);
        var current = updated.Bind(journal, device, device);
        Check(old.Resume("C") is { Status: Completed, State: 16 });
        Check(old.Resume("E").Status == Conflict);
        Check(current.Resume("E") is { Status: Completed, State: 25 });
        Check(current.Current == new ResourceSnapshot<int>(5, 25, null));
        Check(journal.FindResolution("C") == proof);
        Check(device.Calls == 2 && File.ReadAllText(effects) == priorEffects + "D+4;E+10;");
    }
    Console.WriteLine("Upgrade passed: A=11, B=13, C=16 after review, D=20, E=25 under scaled/v2, no retries.");
}

static void Check(bool condition, [CallerArgumentExpression(nameof(condition))] string? assertion = null)
{
    if (!condition) throw new InvalidOperationException(assertion);
}

sealed class Device(string path) : TimeProvider, IReceiver<int>
{
    public int Calls { get; private set; }
    public ReceiverContract Contract => new(ReplaySafety.None);
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;

    public EffectOutcome Apply(RequestKey key, int amount, CancellationToken token)
    {
        if (key.ResourceId != "counter") throw new InvalidOperationException("Unexpected device.");
        Calls++;
        File.AppendAllText(path, FormattableString.Invariant($"{key.RequestId}+{amount};"));
        return key.RequestId == "C" ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int amount, CancellationToken token) =>
        new(Apply(key, amount, token));
}
