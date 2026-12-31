using System.Runtime.CompilerServices;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;
using Group = Immutive.StateMachines.Recovery.IndependentGroup<int, int, int>;
using Request = Immutive.StateMachines.Recovery.Submission<int>;

// A positive quantity removes units. A negative one replenishes the stock.
var stock = new Operation<int, int, int>(new(0, static (s, q) => Decision.Accept(s - q, q),
    static s => s >= 0), "stock/v1", new(TimeSpan.FromSeconds(5), TimeSpan.Zero, true), Guarantee.AtMostOnce);
var initial = new Dictionary<string, int> { ["a"] = 4, ["b"] = 7 };
var folder = Directory.CreateTempSubdirectory();
try
{
    foreach (var a in Enum.GetValues<Case>())
    foreach (var b in Enum.GetValues<Case>())
        CheckPair(a, b);
    CheckRecovery();
    CheckSharedStock();
    CheckCommandCount();
    GroupedBusiness.Check(folder.FullName);
    Console.WriteLine("16 independent pairs matched the oracle before and after restart. Retry cutoff and ABA passed.");
    Console.WriteLine("Two names for one unit allowed two withdrawals. One shared resource allowed only one.");
}
finally { folder.Delete(recursive: true); }

Group Connect(string name, Dictionary<string, int> resources, Port port, bool reopen = false)
{
    string path = Path.Join(folder.FullName, name);
    return reopen ? Group.Open(path, path + ".witness", resources, stock, port, port)
                  : Group.Create(path, path + ".witness", resources, stock, port, port);
}

void CheckPair(Case a, Case b)
{
    string name = $"{a}-{b}";
    var port = new Port { LoseA = a == Case.Lost, LoseB = b == Case.Lost };
    // Deliberately reverse roster order and reuse the same logical ID across resources.
    Request[] requests = [Input("b", b, 3), Input("a", a, 1)];
    var expectedCalls = new List<(RequestKey, int)>();
    var expected = requests.Select(r =>
    {
        // Independent handwritten reference. Neither the rule nor the journal is called.
        int before = initial[r.ResourceId];
        if (r.ExpectedVersion != 0) return new Expected(Conflict, before);
        if (r.Input > before) return new Expected(Rejected, before);
        expectedCalls.Add((new(r.ResourceId, "job"), r.Input));
        return (r.ResourceId == "a" ? a : b) == Case.Lost
            ? new Expected(Uncertain, before) : new Expected(Completed, before - r.Input);
    }).ToArray();

    for (int pass = 0; pass < 2; pass++)
    {
        using var group = Connect(name, initial, port, reopen: pass == 1);
        var results = group.Execute(requests);
        Require(results.Length == requests.Length);
        for (int i = 0; i < results.Length; i++)
        {
            var target = requests[i].ResourceId;
            var (status, state) = expected[i];
            var result = results[i];
            Require(result.Status == status && result.HasState == (status != Conflict));
            if (result.HasState) Require(result.State == state);
            var pending = group.Pending(target);
            Require(group.For(target).Current == new ResourceSnapshot<int>(
                status == Completed ? 1 : 0, state, status == Uncertain ? "job" : null));
            if (status == Uncertain)
                Require(pending is { Status: Uncertain } plan && plan.Key == new RequestKey(target, "job") &&
                    plan.Effect == requests[i].Input && plan.After == state - requests[i].Input);
            else Require(pending == null);
            if (status is Rejected or Conflict) Require(group.For(target).Resume("job").Status == NotFound);
        }
        Require(port.Calls.SequenceEqual(expectedCalls) && port.Writes.SequenceEqual(expectedCalls));
    }

    static Request Input(string resource, Case kind, int units) =>
        new(resource, "job", kind == Case.Stale ? 1 : 0, kind == Case.Excess ? 20 : units);
}

void CheckRecovery()
{
    var port = new Port { LoseA = true, LoseB = true };
    Request a = new("a", "job", 0, 1), b = new("b", "job", 0, 2);
    using (var group = Connect("clock", initial, port))
    {
        Require(group.Execute(a, b).All(r => r.Status == Uncertain));
        Require(group.Execute(a with { Input = 2 }, b with { RequestId = "other" })
            .Select(r => r.Status).SequenceEqual([Conflict, Busy]));
        Require(group.Execute(b with { ExpectedVersion = 1 })[0].Status == Conflict);
    }
    using (var group = Connect("clock", initial, port, reopen: true))
    {
        port.Elapsed = port.Retention - TimeSpan.FromTicks(1);
        Require(group.Execute(a, b).All(r => r.Status == Uncertain) && port.Calls.Count == 2);
        Require(group.For("a").Resume("job").Status == Completed);
        port.Elapsed = port.Retention;
        Require(group.Execute(b)[0].Status == Uncertain);
        Require(group.For("b").Resume("job").Status == NeedsReview);
        var next = group.Execute(b, new Request("a", "refill", 1, -1));
        Require(next[0].Status == NeedsReview && next[1].Status == Completed);
    }
    using var restored = Connect("clock", initial, port, reopen: true);
    Require(restored.For("a").Resume("job").State == 3);
    Require(restored.For("a").Current == new ResourceSnapshot<int>(2, 4, null));
    Require(restored.Execute(a with { RequestId = "stale" })[0].Status == Conflict);
    Require(restored.Pending("b")?.Status == NeedsReview);
    Require(port.Calls.Count == 4 && port.Writes.Count == 3);
    Require(port.Calls[2].Key == new RequestKey("a", "job"));
}

void CheckCommandCount()
{
    var port = new Port();
    var path = Path.Join(folder.FullName, "arity");
    var operation = new Operation<int, int, int>(new(0, (s, n) => n switch
    {
        0 => Decision.Accept(s),
        1 => Decision.Accept(s - 1, 1),
        _ => Decision.Accept(s - 2, 1, 1)
    }), "one");
    using var group = Group.Create(path, path + ".witness", initial, operation, port, port);
    foreach (int n in new[] { 0, 2 })
    {
        try
        {
            group.Execute(new Request("a", "first", 0, 1), new Request("b", "second", 0, n));
            throw new Exception("Invalid command count accepted");
        }
        catch (InvalidOperationException) { }
        Require(port.Calls.Count == 0 && group.Pending("a") == null && group.Pending("b") == null);
    }
    Require(group.Execute(new Request("a", "first", 0, 1), new Request("b", "second", 0, 1))
        .All(r => r.Status == Completed) && port.Calls.Count == 2);
}

void CheckSharedStock()
{
    // Both sales actually draw on the same unit. Distinct IDs do not imply independence.
    var split = new Port();
    using (var group = Connect("split", new() { ["a"] = 1, ["b"] = 1 }, split))
    {
        var sales = group.Execute(new Request("a", "1", 0, 1), new Request("b", "2", 0, 1));
        Require(sales.All(s => s.Status == Completed) && split.Writes.Sum(w => w.Units) == 2);
    }

    var shared = new Port();
    using var owner = Connect("shared", new() { ["stock"] = 1 }, shared);
    try
    {
        owner.Execute(new Request("stock", "1", 0, 1), new Request("stock", "2", 0, 1));
        throw new InvalidOperationException("Two entries for the same resource were admitted.");
    }
    catch (ArgumentException) { }
    var runner = owner.For("stock");
    Require(shared.Calls.Count == 0 && runner.Current == new ResourceSnapshot<int>(0, 1, null));
    Require(runner.Execute("1", 0, 1).Status == Completed);
    Require(runner.Execute("2", 1, 1).Status == Rejected && shared.Writes.Count == 1);
}

static void Require(bool condition, [CallerArgumentExpression(nameof(condition))] string? message = null)
{
    if (!condition) throw new InvalidOperationException(message);
}

enum Case { Confirm, Lost, Excess, Stale }
readonly record struct Expected(ExecutionStatus Status, int State);

sealed class Port : TimeProvider, IReceiver<int>
{
    private readonly Dictionary<RequestKey, TimeSpan> applied = [];
    public bool LoseA, LoseB;
    public readonly TimeSpan Retention = TimeSpan.FromSeconds(2);
    public TimeSpan Elapsed;
    public readonly List<(RequestKey Key, int Units)> Calls = [], Writes = [];
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + Elapsed;
    public ReceiverContract Contract => new(ReplaySafety.Deduplicated, Retention);

    public EffectOutcome Apply(RequestKey key, int units, CancellationToken token)
    {
        Calls.Add((key, units));
        if (applied.TryGetValue(key, out var at) && Elapsed - at < Retention) return EffectOutcome.Confirmed;
        applied[key] = Elapsed;
        Writes.Add((key, units));
        bool lose = key.ResourceId == "a" ? LoseA : LoseB;
        return lose && key.RequestId == "job" ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int units, CancellationToken token) =>
        new(Apply(key, units, token));
}
