using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using static Immutive.StateMachines.Recovery.ExecutionStatus;
using Group = Immutive.StateMachines.Recovery.IndependentGroup<int, int, int>;
using Request = Immutive.StateMachines.Recovery.Submission<int>;

var folder = Directory.CreateTempSubdirectory();
var op = new Operation<int, int, int>(new(0, (s, i) => Decision.Accept(s + i, i),
    s => s >= 0), "count/v1", new(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);
var initial = new Dictionary<string, int> { ["a"] = 0, ["b"] = 5, ["c"] = 7 };
var port = new Port();
Group Connect(string name, bool create, Dictionary<string, int>? members = null)
{
    var path = Path.Join(folder.FullName, name);
    return create ? Group.Create(path, path + ".proof", members ?? initial, op, port)
        : Group.Open(path, path + ".proof", members ?? initial, op, port);
}

try
{
    var a = new Request("a", "X", 0, 1);
    var b = new Request("b", "X", 0, 3);
    var c = new Request("c", "X", 0, 2);
    using (var group = Connect("input", true))
    {
        Check(group.Execute().Length == 0);
        Throws<ArgumentException>(() => group.Execute(a, b with { ResourceId = "absent" }));
        Throws<ArgumentException>(() => group.Execute(a, c with { RequestId = " " }));
        Check(group.Pending("a") == null && port.Calls == 0);
        Request[] work = [a, b, c];
        port.Send = key =>
        {
            Check(group.Execute(c).Single().Status == Busy && group.For("a").Resume("X").Status == Busy);
            Check(group.For("a").Current.Version == 0 && group.Pending("c") != null);
            work[2] = a;
            if (key.ResourceId == "b") throw new IOException("lost");
            return EffectOutcome.Confirmed;
        };
        Throws<IOException>(() => group.Execute(work));
        Check(port.Calls == 2);
    }
    Throws<InvalidDataException>(() => Connect("input", false, new() { ["a"] = 0 }));
    Throws<InvalidDataException>(() => Connect("input", false, new() { ["a"] = 0, ["b"] = 5, ["d"] = 7 }));
    Throws<InvalidDataException>(() => Connect("input", false, new() { ["a"] = 0, ["b"] = 5, ["c"] = 8 }));
    using (var group = Connect("input", false, new() { ["b"] = 5, ["c"] = 7, ["a"] = 0 }))
    {
        Check(group.For("a").Resume("X").Status == Completed);
        Check(group.Pending("b")?.Effect == 3 && group.Pending("c")?.Effect == 2);
        Check(group.Execute(a, b, c).Select(x => x.Status).SequenceEqual([Completed, Uncertain, Uncertain]));
        Check(port.Calls == 2);
    }

    BoundOperation<int, int, int> retained;
    using (var group = Connect("async", true))
    {
        retained = group.For("a");
        var attempt = retained.ExecuteAsync("Y", 0, 2);
        Check(!attempt.IsCompleted && group.For("b").Execute("X", 0, 3).Status == Busy);
        Throws<InvalidOperationException>(group.Dispose);
        Check(group.Execute(a, b).All(r => r.Status == Busy));
        port.Wait.SetResult(EffectOutcome.Confirmed);
        Check((await attempt).Status == Completed && retained.Current.State == 2);
    }
    Throws<ObjectDisposedException>(() => retained.Resume("Y"));
    Throws<ObjectDisposedException>(() => _ = retained.Current);

    // The receiver declaration can change after a previous call within a batch.
    port.Send = _ => { port.Changed = true; return EffectOutcome.Confirmed; };
    using (var group = Connect("policy", true))
    {
        Check(group.Execute(a, b).Select(x => x.Status).SequenceEqual([Completed, Conflict]));
        Check(group.Pending("b")?.Status == Uncertain);
    }
    port.Changed = false;
    port.Send = _ => EffectOutcome.Confirmed;

    foreach (var phase in new[] { "batch-intent-ready", "batch-intent-committed",
                                   "batch-final-ready", "batch-final-committed" })
    {
        bool final = phase.Contains("final");
        int before = port.Calls;
        using (var group = Connect(phase, true))
        {
            var member = group.For("c");
            IndexedFaults.OnPhase = p => { if (phase == p) throw new IOException(p); };
            try { Throws<IOException>(() => group.Execute(a, b)); }
            finally { IndexedFaults.OnPhase = null; }
            Check(port.Calls - before == (final ? 2 : 0));
            Throws<InvalidOperationException>(() => group.Execute(c));
            Throws<InvalidOperationException>(() => member.Resume("X"));
            Throws<InvalidOperationException>(() => _ = member.Current);
        }
        using var reopened = Connect(phase, false);
        foreach (string id in new[] { "a", "b" })
        {
            bool closed = phase == "batch-final-committed";
            Check(reopened.For(id).Current.Version == (closed ? 1 : 0));
            Check((reopened.Pending(id) != null) == (phase == "batch-intent-committed" || phase == "batch-final-ready"));
        }
    }
    Console.WriteLine("Roster, exception prefix, lease, contract drift and four ambiguous commit outcomes passed.");
}
finally { folder.Delete(recursive: true); }

static void Check(bool value)
{
    if (!value) throw new InvalidOperationException("Group contract failure");
}

static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T)}");
}

sealed class Port : IReceiver<int>
{
    internal int Calls;
    internal bool Changed;
    internal Func<RequestKey, EffectOutcome> Send = _ => throw new Exception("Unexpected call");
    internal TaskCompletionSource<EffectOutcome> Wait = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ReceiverContract Contract => Changed ? new(ReplaySafety.Idempotent) : new(ReplaySafety.None);
    public EffectOutcome Apply(RequestKey key, int effect, CancellationToken token)
    {
        Calls++;
        return Send(key);
    }
    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int effect, CancellationToken token) => new(Wait.Task);
}
