using Immutive.StateMachines;
using System.Runtime.CompilerServices;
using static Immutive.StateMachines.ExecutionStatus;
using static Immutive.StateMachines.Decision<int, int>;
using Journal = Immutive.StateMachines.OperationJournal<int, int, int>;
using Machine = Immutive.StateMachines.StateMachine<int, int, int>;
using Op = Immutive.StateMachines.Operation<int, int, int>;

var frozen = Convert.FromBase64String(File.ReadAllText(Path.Join(AppContext.BaseDirectory, "beta1.log.b64")));
var proof = new ResolutionEvidence(new("counter", "C"), 2, Resolution.Applied, "receiver/C");
var baseline = new Machine(10, (s, n) => Accept(s + n, n), s => s >= 0);
var doubled = new Machine(10, (s, n) => Accept(s + 2 * n, 2 * n), s => s >= 0);
var lower = new Machine(10, (s, n) => n < 4 ? Reject("amount") : Accept(s+n,n), s => s >= 0);
var upper = new Machine(10, (s, n) => n > 2 ? Reject("amount") : Accept(s+n,n), s => s >= 0);
int guard = 0, acceptance = 0, output = 0, full = 0, extended = 0;
var dir = Directory.CreateTempSubdirectory();
try
{
    Console.WriteLine("candidate    id    step-C       A           resume-C    resolve-C");
    Probe("control", baseline, "16/3");
    Probe("minimum", lower, "amount");
    Probe("maximum", upper, "amount");
    Probe("scale", doubled, "19/6");
    Probe("effect", new(10, (s,n) => Accept(s+n, 2*n), s => s >= 0), "16/6");
    Probe("state", new(10, (s,n) => Accept(s+n+1, n), s => s >= 0), "17/3");
    Probe("target", new(10, (s,n) => Accept(s+n,n), s => s is >= 0 and <= 15), "rejected", block: true);
    Probe("source", new(10, (s,n) => Accept(s+n,n), s => s is >= 0 and <= 12), "rejected", invalid: true);
    Probe("new-id", doubled, "19/6", definition: "add/v2", block: true);
    Probe("future", new(10, (s,n) => n > 3 ? Reject("amount") : Accept(s+n,n), s => s >= 0), "16/3");
    Check((guard, acceptance, output, full, extended) == (2, 4, 6, 7, 8));
    Console.WriteLine($"8 v1 mutations: bind/receipt={guard} accepted={acceptance} +state={output} +effect={full} +next={extended}");
    // Derive the nearest correction from independently specified candidates.
    foreach (var (name, rule, expected) in new[]{("minimum",lower,4),("maximum",upper,2)})
    {
        var allowed = new[]{2,4}.Where(n => rule.Step(13,n).Accepted).ToArray();
        Check(allowed.SequenceEqual([expected]));
        Console.WriteLine($"{name} at 13: correction={allowed.Single()}");
    }
    Migrate();
}
finally { dir.Delete(true); }

string PathFor(string name) => Path.Join(dir.FullName, name + ".log");
Journal Reset(string name)
{
    var path = PathFor(name);
    File.WriteAllBytes(path, frozen);
    return Journal.OpenFile(path,"counter",10);
}

void Probe(string name, Machine machine, string expected, bool block=false,
           string definition="add/v1", bool invalid=false)
{
    using var log = Reset(name);
    var device = new Sink();
    var plan = log.Pending!.Value;
    Check(plan is { Before:13, Input:3, After:16, Effect:3, Status:Uncertain });
    var step = machine.Step(plan.Before, plan.Input);
    var value = step.Accepted ? $"{step.State}/{step.Effect}" : step.Error == "amount" ? "amount" : "rejected";
    Check(value == expected);
    if (name != "control" && definition == "add/v1")
    {
        if (!step.Accepted) ++acceptance;
        if (!step.Accepted || step.State != 16) ++output;
        bool differs = !step.Accepted || step.State != 16 || step.Effect != 3;
        if (differs) ++full;
        var next = machine.Step(16,4);
        if (differs || !next.Accepted || next.State != 20 || next.Effect != 4) ++extended;
    }
    var op = new Op(machine,definition);
    if (invalid)
    {
        try { op.Bind(log, device); throw new InvalidOperationException("Unexpected binding"); }
        catch (ArgumentException e) when (e.ParamName == "journal") { ++guard; }
        Check(log.Pending == plan && device.Calls.Count == 0);
        Console.WriteLine($"{name,-12} {definition[4..],-5} {value,-12} bind rejected");
        return;
    }
    var runner = op.Bind(log,device);
    var a = runner.Resume("A");
    var c = runner.Resume("C");
    var final = runner.Resolve(proof);
    if (definition == "add/v1" && final.Status == Conflict) ++guard;
    if (definition != "add/v1") Check(a.Status == Conflict);
    else Check(a is { Status:Completed, State:11 });
    if (block)
        Check(c.Status == Conflict && final.Status == Conflict && log.Pending == plan);
    else
        Check(c.Status == NeedsReview && final is { Status:Completed, State:16 } && log.Pending == null);
    Check(device.Calls.Count == 0);
    Console.WriteLine($"{name,-12} {definition[4..],-5} {value,-12} {a.Status,-11} {c.Status,-11} {final.Status}");
    if (name == "future")
    {
        Check(machine.Step(16,4).Error == "amount" && baseline.Step(16,4).Accepted);
        Check(runner.Execute("D",3,4).Status == Rejected && device.Calls.Count == 0);
        Console.WriteLine("future: D rejected, counter remains 16");
    }
}

void Migrate()
{
    var old = new Op(baseline, "add/v1");
    var next = new Op(doubled, "add/v2");
    var device = new Sink();
    using (var log = Reset("upgrade"))
    {
        Check(next.Bind(log,device).Resume("C").Status == Conflict);
        var prior = old.Bind(log,device);
        Check(prior.Resume("C").Status == NeedsReview && prior.Resolve(proof) is {Status:Completed,State:16});
        Check(device.Calls.Count == 0);
    }
    using (var log = Journal.OpenFile(PathFor("upgrade"),"counter",10))
    {
        var runner = next.Bind(log, device);
        Check(runner.Execute("C",2,3).Status == Conflict);
        Check(runner.Execute("D",3,4) is {Status:Completed, State:24});
    }
    using (var log = Journal.OpenFile(PathFor("upgrade"),"counter",10))
    {
        var runner = next.Bind(log,device);
        Check(runner.Resume("C").Status == Conflict && log.FindResolution("C") == proof);
        Check(old.Bind(log,device).Resume("C") is {Status:Completed,State:16});
        Check(runner.Resume("D") is {Status:Completed,State:24});
        Check(runner.Current == new ResourceSnapshot<int>(4,24,null));
        Check(device.Calls.SequenceEqual([("D",8)]));
    }
    Console.WriteLine("migration: v1/C=16 v2/D=24 current=24 sends=D+8");
}
static void Check(bool ok, [CallerArgumentExpression(nameof(ok))]string? expression=null)
{
    if (!ok) throw new InvalidOperationException(expression);
}
sealed class Sink : IReceiver<int>
{
    public ReceiverContract Contract => new(ReplaySafety.None);
    public List<(string, int)> Calls { get; } = [];
    public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token)
    {
        Calls.Add((key.RequestId,effect));
        return EffectOutcome.Confirmed;
    }
    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token)
        => new(Apply(key, effect, token));
}
