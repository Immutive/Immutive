using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Immutive.StateMachines;

CheckDecisions();
CheckFailures();
CheckLocal();
await CheckConcurrentInputs();
await CheckPausedReceiver();
Console.WriteLine("Handling passed (512 calls across four concurrent writers, reversed consumption, 2048 released commands).");

static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? test = null)
{
    if (!ok) throw new InvalidOperationException($"Failed: {test}");
}

static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}");
}

static void CheckDecisions()
{
    int calls = 0;
    Decision<int, int> Decide(int state, string input)
    {
        calls++;
        return input switch
        {
            "skip" => Decision.Accept(state),
            "advance" => Decision.Accept(state + 1),
            "emit" => Decision.Accept(state, 0),
            "batch" => Decision.Accept(state + 1, state, 0, state),
            _ => Decision.Reject("blocked")
        };
    }
    static bool Valid(int value) => value is >= 0 and <= 2;
    Throws<ArgumentException>(() => new Transition<int, string, int>(-1, Decide, isValid: Valid));
    var rule = new Transition<int, string, int>(0, Decide, isValid: Valid);
    var one = rule.Start();
    var two = rule.Start();
    var initial = one.Current;
    var invalid = rule.Step(-1, "batch");
    Require(calls == 0 && !invalid.Accepted && invalid.State == -1 && invalid.Commands.IsEmpty);
    Require(initial.State == 0 && initial.Version == 0);

    // The version counts acceptances, including self-loops and silent changes.
    void Expect(string input, bool accepted, int state, long version, params int[] output)
    {
        var before = one.Current;
        calls = 0;
        var prediction = rule.Step(before.State, input);
        Require(calls == 1 && prediction.Accepted == accepted && prediction.State == state);
        Require(prediction.Commands.SequenceEqual(output));
        Require(one.Current.Version == before.Version && one.Current.State == before.State);
        var receipt = one.Handle(input);
        Require(calls == 2 && receipt.Accepted == accepted && receipt.State == state && receipt.Version == version);
        Require(receipt.Error == prediction.Error && (accepted ? receipt.Error == null : !string.IsNullOrWhiteSpace(receipt.Error)));
        if (input == "deny") Require(receipt.Error == "blocked");
        Require(receipt.Commands.SequenceEqual(output));
        var enumerated = new List<int>();
        foreach (var command in receipt) enumerated.Add(command);
        Require(enumerated.SequenceEqual(output));
        enumerated.Clear();
        foreach (var command in receipt) enumerated.Add(command);
        Require(enumerated.SequenceEqual(output));
        Require(one.Current.State == state && one.Current.Version == version);
    }

    Expect("deny", false, 0, 0);
    Expect("skip", true, 0, 1);
    Expect("advance", true, 1, 2);
    Expect("batch", true, 2, 3, 1, 0, 1);
    Expect("batch", false, 2, 3); // Invalid target discards even a nonempty proposal.
    Expect("deny", false, 2, 3);
    Expect("emit", true, 2, 4, 0);
    Require(initial.State == 0 && initial.Version == 0);
    Require(two.Current.State == 0 && two.Current.Version == 0);
    Require(two.Handle("advance").Version == 1 && one.Current.Version == 4);
}

static void CheckFailures()
{
    Throws<ArgumentException>(() => Decision.Accept<int, string>(0, default(ImmutableArray<string>)));
    Throws<ArgumentNullException>(() => Decision.Accept<int, string>(0, "ok", null!));
    Throws<ArgumentException>(() => Decision.Reject(" "));
    StateMachine<int, string, int>? machine = null;
    Decision<int, int> Decide(int state, string input)
    {
        if (input == "nested") machine!.Handle("ok");
        if (input == "throw") throw new FormatException();
        if (input == "default") return default;
        return Decision.Accept(input == "validate" ? 10 : state + 1, state);
    }
    bool Valid(int state)
    {
        if (state == 10) throw new ArithmeticException();
        return state >= 0;
    }
    machine = new Transition<int, string, int>(0, Decide, isValid: Valid).Start();
    Require(machine.Handle("ok").Version == 1);
    Throws<ArgumentNullException>(() => machine.Handle(null!));
    Throws<FormatException>(() => machine.Handle("throw"));
    Throws<ArithmeticException>(() => machine.Handle("validate"));
    Throws<InvalidOperationException>(() => machine.Handle("default"));
    Throws<InvalidOperationException>(() => machine.Handle("nested"));
    Require(machine.Current.State == 1 && machine.Current.Version == 1);
    var next = machine.Handle("ok");
    Require(next.Accepted && next.Version == 2 && next.State == 2 && next.Commands.SequenceEqual([1]));
}

static void CheckLocal()
{
    StateMachine<int, int>? machine = null;
    var rule = new Transition<int, int>(0, (state, delta) =>
    {
        if (delta == 99) machine!.Handle(1);
        return delta < 0 ? Decision.Reject("negative") : Decision.Accept(state + delta);
    }, isValid: state => state <= 2);
    machine = rule.Start();
    Require(machine.Current.Version == 0 && machine.Current.State == 0);
    var zero = machine.Handle(0);
    Require(zero.Accepted && zero.State == 0 && zero.Version == 1 && zero.Error == null);
    var denied = machine.Handle(-1);
    Require(!denied.Accepted && denied.Version == 1 && denied.State == 0 && denied.Error == "negative");
    var invalid = machine.Handle(3);
    Require(!invalid.Accepted && invalid.Version == 1 && invalid.State == 0);
    Throws<InvalidOperationException>(() => machine.Handle(99));
    var next = machine.Handle(2);
    Require(next.Accepted && next.Version == 2 && next.State == 2);
}

static async Task CheckConcurrentInputs()
{
    const int writers = 4, perWriter = 128;
    int evaluations = 0;
    var machine = new Transition<int, int, Notice>(0, (total, id) =>
    {
        Interlocked.Increment(ref evaluations);
        return id % 7 == 0 ? Decision.Reject("blocked")
            : Decision.Accept(total + id, new Notice(id, total), new Notice(id, total + id));
    }).Start();
    using var ready = new Barrier(writers);
    var timeout = TimeSpan.FromSeconds(30);
    var tasks = Enumerable.Range(0, writers).Select(writer => Task.Factory.StartNew(() =>
    {
        var batch = new List<Observation>();
        Require(ready.SignalAndWait(timeout));
        long previous = 0;
        for (int i = 1; i <= perWriter; i++)
        {
            int id = writer * perWriter + i;
            var receipt = machine.Handle(id);
            var current = machine.Current;
            Require(receipt.Accepted == (id % 7 != 0));
            Require(receipt.Error == (receipt.Accepted ? null : "blocked"));
            Require(receipt.Version >= previous && current.Version >= receipt.Version);
            previous = current.Version;
            batch.Add(new(id, receipt.Version, receipt.State, receipt.Commands, current.Version, current.State));
        }
        return batch;
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
    var rows = (await Task.WhenAll(tasks).WaitAsync(timeout)).SelectMany(batch => batch).ToArray();

    // Rebuild a sequential history from IDs and commit versions. Neither Step nor
    // a second machine supplies the expected totals, command arguments or snapshots.
    var totals = new List<int> { 0 };
    foreach (var row in rows.Where(x => x.Id % 7 != 0).OrderBy(x => x.Version))
    {
        Require(row.Version == totals.Count);
        int before = totals[^1];
        totals.Add(before + row.Id);
        Require(row.Commands.SequenceEqual([new Notice(row.Id, before), new Notice(row.Id, totals[^1])]));
    }
    foreach (var row in rows)
    {
        if (row.Id % 7 == 0) Require(row.Commands.IsEmpty);
        Require(row.State == totals[(int)row.Version] && row.ObservedState == totals[(int)row.ObservedVersion]);
    }
    Require(rows.Length == writers * perWriter && evaluations == rows.Length);
    Require(machine.Current.Version == totals.Count - 1 && machine.Current.State == totals[^1]);
}

static async Task CheckPausedReceiver()
{
    var machine = new Transition<int, int, Payload>(0, (s, id) => Decision.Accept(s + 1, new Payload(id))).Start();
    var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var timeout = TimeSpan.FromSeconds(30);
    var first = Task.Run(async () =>
    {
        var early = machine.Handle(101);
        paused.SetResult();
        await resume.Task.WaitAsync(timeout);
        Require(early.Version == 1 && early.State == 1 && early.Commands.Single().Id == 101);
        return early.Commands;
    });
    await paused.Task.WaitAsync(timeout);
    var later = machine.Handle(202);
    Require(later.Version == 2 && later.Commands.Single().Id == 202);
    var discarded = Discard(machine);
    GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
    Require(discarded.All(reference => !reference.TryGetTarget(out _)));
    Require(machine.Current.Version == 2050 && machine.Current.State == 2050);
    resume.SetResult();
    var earlier = await first.WaitAsync(timeout);
    Require(earlier.Single().Id == 101 && later.Commands.Single().Id == 202);
    var last = machine.Handle(303);
    Require(last.Version == 2051 && last.Commands.Single().Id == 303);
    GC.KeepAlive(machine);
}

// Drop even the last receipt before collection. The issuer and two caller-owned
// batches stay live. The state and rule hold no references to individual payloads.
[MethodImpl(MethodImplOptions.NoInlining)]
static WeakReference<Payload>[] Discard(StateMachine<int, int, Payload> machine)
{
    var dropped = new WeakReference<Payload>[2048];
    for (int i = 0; i < dropped.Length; i++)
        dropped[i] = new(machine.Handle(i).Commands.Single());
    return dropped;
}

sealed record Payload(int Id);
readonly record struct Notice(int Id, int Total);
readonly record struct Observation(int Id, long Version, int State, ImmutableArray<Notice> Commands,
    long ObservedVersion, int ObservedState);
