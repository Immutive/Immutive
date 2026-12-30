# Immutive.StateMachines

[日本語](README.ja.md) · .NET 10 · 0.1.0-alpha.5 · local preview

Define a decision once in ordinary C# and recover a lost reply only when the receiver’s guarantees allow a safe retry.

The [warehouse example](#keep-shipping-when-one-warehouse-loses-a-reply) in alpha 5 groups durable writes and reconciles one lost reply.

## Keep the last value when a limit is exceeded

Send 1, 1, 0 and −1 to a counter limited to 0 through 3. The second command exceeds the limit. The third is invalid in its own right. The value stays at 3 after both.

```csharp
using Immutive.StateMachines;

var counter = new StateMachine<int, int>(
    initial: 2,
    decide: (count, delta) => delta is -1 or 1
        ? Decision<int>.Accept(count + delta)
        : Decision<int>.Reject("Use +1 or -1."),
    isValid: count => count is >= 0 and <= 3);

var state = counter.Initial;
foreach (var delta in new[] { 1, 1, 0, -1 })
{
    var result = counter.Step(state, delta);
    state = result.State;
    Console.WriteLine($"{state} {result.Error ?? "OK"}");
}
```

```text
3 OK
3 Invalid target state.
3 Use +1 or -1.
2 OK
```

`Initial` is a checked starting point. The caller holds the current state. `Step` checks the source before calling `decide` once. When the proposal from `Accept` passes `isValid`, `Accepted` is true and `State` contains the next value. `Error` explains a rejection.

| Situation | Result and action |
| --- | --- |
| Invalid initial state | The constructor throws `ArgumentException`. Check the initial value and invariant. |
| Invalid source | `Invalid source state.` The original invalid value is returned. Restore a valid snapshot. |
| Domain rejection | The reason passed to `Reject` is returned. Correct the input. |
| Invalid proposal | `Invalid target state.` The source is retained. |
| Rule returned `default` | `InvalidOperationException`. Return `Accept` or `Reject` on every path. |

Omitting `isValid` disables state constraints. Use non-null types and deeply immutable states, inputs and effect descriptions. Keep decisions and predicates pure. Mutations of shared references cannot be detected automatically or undone. Exceptions propagate to the caller.

## Run and install

Use the .NET 10 SDK. The indexed and warehouse examples also require Linux and SQLite 3.37+. Run the following commands from the extracted ZIP. With a [source checkout](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines), first run `dotnet pack src/Immutive.StateMachines -c Release` to create the package in `packages`.

```sh
dotnet run --project samples/Counter -c Release
dotnet run --project samples/Operations -c Release
dotnet run --project samples/Recovery -c Release
dotnet run --project samples/Local -c Release
dotnet run --project samples/Indexed -c Release
dotnet run --project samples/Group -c Release
```

The first program prints the four lines above. The second exercises editing an order line, dispensing from a device, importing a batch and publishing a report. Each example checks the normal and lost-reply paths, rejection without dispatch and repeat submissions. All four use the same `ReconcileFromFile` procedure to verify an external receipt and check that the dispatch count stays at one after reopening.

For an existing .NET 10 project, replace `/path/to/packages` with the absolute directory containing the nupkg. Keep the directory available as a NuGet source for future clean restores. There are no additional NuGet dependencies. The indexed and warehouse samples and full verification require Linux with libsqlite3.so.0 (SQLite 3.37+).

```sh
dotnet add package Immutive.StateMachines --version 0.1.0-alpha.5 --source /path/to/packages
```

## When the device stops responding

The device dispenses 3 of 8 units and its reply is lost. It remembers each key for 24 hours. At 23 hours we retry, at 24 or 48 we stop. No real device is involved. [Device.Decide](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/samples/Operations/Business.cs) checks the guard and quantity and proposes the new stock and dispense command. Include that source file in the same project to run this program.

```csharp
using Immutive.StateMachines;
using Operations;

var machine = new StateMachine<Device.Station, Device.Release, Device.Dispense>(
    new(8), Device.Decide, s => s.Stock >= 0);
var release = new Operation<Device.Station, Device.Release, Device.Dispense>(
    machine, "release/v1",
    new Assumptions(TimeSpan.FromHours(48), TimeSpan.Zero, RecoveryWithinWindow: true),
    Guarantee.AtMostOnce);

foreach (int hours in new[] { 23, 24, 48 })
{
    var device = new Simulator();
    var journal = new OperationJournal<Device.Station, Device.Release, Device.Dispense>(
        "station-1", machine.Initial);
    var runner = release.Bind(journal, device, device);
    var first = await runner.ExecuteAsync("A", 0, new(3, GuardClosed: true));
    var next = runner.Execute("B", 0, new(1, GuardClosed: true));

    device.Hour = hours;
    var recovered = runner.Resume("A");
    Console.WriteLine($"{hours}h {first.Status} {next.Status} {recovered.Status} " +
        $"stock={runner.Current.State.Stock} writes={device.Writes}");
}

sealed class Simulator : TimeProvider, IReceiver<Device.Dispense>
{
    private readonly Dictionary<RequestKey, int> applied = new();
    public int Hour { get; set; }
    public int Writes { get; private set; }
    public ReceiverContract Contract => new(ReplaySafety.Deduplicated, TimeSpan.FromHours(24));
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddHours(Hour);

    public EffectOutcome Apply(RequestKey key, Device.Dispense effect, CancellationToken token)
    {
        if (!applied.TryGetValue(key, out int first) || Hour - first >= 24)
        {
            applied[key] = Hour;
            Writes++;
            return EffectOutcome.Unknown;
        }
        return EffectOutcome.Confirmed;
    }

    public async ValueTask<EffectOutcome> ApplyAsync(
        RequestKey key, Device.Dispense effect, CancellationToken token)
    {
        await Task.Yield();
        return Apply(key, effect, token);
    }
}
```

```text
23h Uncertain Busy Completed stock=5 writes=1
24h Uncertain Busy NeedsReview stock=8 writes=1
48h Uncertain Busy NeedsReview stock=8 writes=1
```

`Uncertain` means no conclusive reply. `Busy` means A blocked B. The 8 for `NeedsReview` is the last committed local stock. The remote quantity is unknown to the caller. The simulator exposes `writes` only for observation. Each line is an independent experiment. The example assumes zero delivery delay on a manually advanced clock. Real systems need a justified upper bound.

### Responsibilities

- `StateMachine<S,I,E>.Step` proposes an effect. `Operation` uses the same decision for synchronous and asynchronous execution and exploration. Each accepted transition proposes one effect. Editing and reporting allow repeated writes with the `SameOutcome` contract. Dispensing and additive imports use `AtMostOnce` to forbid even a second identical write.
- Pass a stable logical ID, source version and input to `Execute` or `ExecuteAsync`. `Rejected` creates no entry or dispatch. Acceptance records one unresolved plan per resource before sending. The journal writes synchronously. Receivers can suspend. Each call makes at most one attempt.
- `Resume` and `ResumeAsync` reuse the saved plan without rerunning its decision. In automatic recovery a `Confirmed` response and a successful completion append establish `Completed` and advance the current state and version. `Resume("A")` returns A's historical receipt. After 8 → 5 → 2, A still reports 5 and `runner.Current.State` is 2.
- `Conflict` can indicate a version, payload, definition or contract mismatch. `NotFound` means the ID has no record. Both and `Busy` have `HasState` false. Check the authoritative log and current snapshot before interpreting a missing record.
- Exceptions and cancellation propagate. Cancellation before admission records nothing. After dispatch the effect may have happened. Recover the same ID from the latest log. A positive receipt wins over late cancellation. `NeedsReview` is terminal for automatic recovery and blocks new work. Reconcile externally before proceeding. The file example below demonstrates the review procedure.

### Matching assumptions to guarantees

`release.Analyze(device.Contract)` checks the declaration against the requirement. Let W be the maximum time to a retry decision, D the maximum time from a decision to atomic application and R the retention period starting at the first application. To cover the full window, **R > W + D**. The key expires at equality. `RequiredRetention` gives W + D + 1 tick if representable. D includes local suspension, initial logging and network delays.

- By default each retry is restricted to a safe interval. `CanReplay` checks elapsed time E against 0 ≤ E ≤ W and E < R − D. Unknown retention or delay disables reliance on deduplication. `Idempotent` only works with `SameOutcome` when even late writes and secondary effects are harmless.
- `CoversWindow` checks coverage. `CompletionSupported` additionally assumes the host can resume, communicate reliably and persist the result within that window. `Bind(..., requireAutomaticCompletion: true)` rejects insufficient contracts before dispatch with a `Limitation` message. That would reject the 24-hour receiver here. Actual compliance and the time of recovery cannot be established from declarations alone.
- `OperationJournal` defaults to memory. For custom storage supply an `append` callback that atomically persists one record before returning and the entire `history` from the same starting value. Reopen the authoritative log after a write exception. [Restart tests](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/RestartV2) kill processes between writes. Torn media and physical power failures are outside this test.
- Use one owner and one log per resource across all processes. Runners share one live journal. Never truncate history or reuse IDs. Preserve value equality of states, inputs and effects through storage. Change the definition ID for changes in rules, device identity or encoding. Resolve pending work under its original definition. History grows linearly with accepted requests.
- Key and effect must be atomic on a deduplicating receiver. Hidden duplicate sends must be excluded and elapsed time must never be underestimated across restarts. A negative interval is rejected, but `TimeProvider.System` alone cannot prevent clock skew. Hardware interlocks and guard checks at the time of motion remain the receiver's responsibility.
- The [alpha 1](https://github.com/Immutive/Immutive/blob/7189f3bdceba3ec8fb9c8347755c273cf1dd4498f30525b8610c875ac2fcb965/docs/experiments/state-machines/README.md) per-ID `DurableMachine` is retained for comparison. Use `Operation` for bounded replay, admission and resource state.

## Reopen the file and resolve an uncertain request

In [this example](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/samples/Local/Program.cs), a device dispenses 3 of 8 units and loses the reply. The host reopens its file, freezes retries and consults the device's independent records before dispensing one more unit. The simulated device lives in memory.

```csharp
using Immutive.StateMachines;
using Journal = Immutive.StateMachines.OperationJournal<int, int, int>;

var machine = new StateMachine<int, int, int>(8, (stock, count) => count > 0
    ? Decision<int, int>.Accept(stock - count, count)
    : Decision<int, int>.Reject("Use a positive quantity."), stock => stock >= 0);
var release = new Operation<int, int, int>(machine, "release/v1",
    new Assumptions(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);

var device = new SimulatedDevice();
var folder = Directory.CreateTempSubdirectory();
var path = Path.Combine(folder.FullName, "station.log");
try
{
    using (var journal = Journal.CreateFile(path, "station", machine.Initial))
    {
        var app = release.Bind(journal, device);
        Console.WriteLine(app.Execute("A", 0, 3).Status);
    }

    // The device has its own records and survives closing the host.
    using (var journal = Journal.OpenFile(path, "station", machine.Initial))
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

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int quantity, CancellationToken token) =>
        new(Apply(key, quantity, token));

    // Each call finishes synchronously, with no delayed deliveries in this simulation.
    public ResolutionEvidence? CheckReceipt(RequestKey key, long version, int quantity) =>
        dispensed.Count(row => row.Key == key) == 1 && dispensed.Contains((key, quantity))
            ? new(key, version, Resolution.Applied, "station/receipt/" + key.RequestId)
            : null;
}
```

```text
Uncertain
NeedsReview
Completed stock=5
Completed stock=4 writes=2
```

- Inspect `journal.Pending` without sending anything. Call `RequestReview(key, version)` to freeze automatic retries. An expired replay can also lead to `NeedsReview`. Read the latest published state from `Current`.
- `Resolve(evidence)` checks the resource, request ID and source version before recording a conclusion and reference. `Applied` commits the proposal. `NotAppliedAndFenced` keeps the source and returns `NotApplied`. Both close the ID and advance the version by one. Repeating identical evidence returns the original receipt. Contradictory evidence yields `Conflict`. Look up the reference with `journal.FindResolution("A")`.
- The application must authenticate the external record, match the payload and rule out harmful late arrivals. A negative result requires proof that the effect never happened and can no longer happen. An empty lookup, timeout or silence leaves the request pending. The [multi-process test](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/Disk) records a receiver-side block on that key first.
- `CreateFile` only creates a new file. `OpenFile` requires the original file, matching resource, model types and assemblies, and starting value. Replacing a file after a failed open can cause duplicates. The demo alone deletes its temporary data. Keep one stable protected path per real resource and dispose after all work finishes.
- Files contain plaintext. Each strict JSON record has a 16 MiB limit and a round-trip equality check before writing. Equality must capture all business-relevant data. Keep secrets out of evidence references. Every append and reopen calls `Flush(true)`. This requires a single owner honoring file exclusion, a durable directory entry and storage that honors flushes.
- Partial records, checksum failures and invalid sequences stop recovery without truncation. SHA-256 cannot protect against deletion of whole trailing records, rollback or deliberate modification. A test demonstrates that a complete version 1 prefix still opens after version 2 exists. Keep the application stopped until the authoritative log is established. Physical power loss and multi-host ownership remain outside this test.

## Restart without replaying history

Change a line quantity from 2 to 3 with A and back to 2 with B. A still reports order revision 5, while the latest order is revision 6. Opening the old copy with the current witness fails. Include [the decision code](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/samples/Operations/Business.cs) in the same project.

This experiment uses Linux with system SQLite 3.37 or newer (`libsqlite3.so.0`). **Restoring both the data and its witness together defeats rollback detection.** The sample runs in a temporary directory with simulated orders.

```csharp
using Immutive.StateMachines;
using Operations;
using Journal = Immutive.StateMachines.OperationJournal<Operations.Edit.Order, Operations.Edit.Change, Operations.Edit.SaveOrder>;

var initial = new Edit.Order(4, 50, new(5, new(2, 10), new(1, 5)));
var edit = new Operation<Edit.Order, Edit.Change, Edit.SaveOrder>(
    new(initial, Edit.Decide), "edit/v1",
    new Assumptions(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);
var receiver = new OrderService(initial);
var demo = Directory.CreateTempSubdirectory();
var data = Path.Join(demo.FullName, "orders.db");
var witness = Path.Join(demo.FullName, "protected.db");
try
{
    using (var journal = Journal.CreateIndexed(data, witness, "order-7", initial))
    {
        var app = edit.Bind(journal, receiver);
        var a = app.Execute("A", 0, new(4, 0, 3));
        Console.WriteLine($"A {a.Status} revision={a.State.Revision}");
    }

    // Copy only a closed database. A real service protects the witness independently.
    var old = Path.Join(demo.FullName, "old.db");
    File.Copy(data, old);
    using (var journal = Journal.OpenIndexed(data, witness, "order-7", initial))
    {
        var app = edit.Bind(journal, receiver);
        var b = await app.ExecuteAsync("B", 1, new(5, 0, 2));
        Console.WriteLine($"B {b.Status} revision={b.State.Revision}");
    }

    using (var journal = Journal.OpenIndexed(data, witness, "order-7", initial))
    {
        var app = edit.Bind(journal, receiver);
        var historical = app.Resume("A");
        var current = app.Current;
        Console.WriteLine($"A receipt={historical.State.Revision} current={current.State.Revision} writes={receiver.Writes}");
        if (current.Version != 2 || current.State.Group != initial.Group || current.State.Revision != 6 ||
            app.Execute("C", 0, new(4, 0, 1)).Status != ExecutionStatus.Conflict || receiver.Writes != 2)
            throw new InvalidOperationException("Stale update");
    }

    try
    {
        using var stale = Journal.OpenIndexed(old, witness, "order-7", initial);
        throw new InvalidOperationException("Accepted an old snapshot");
    }
    catch (InvalidDataException) { Console.WriteLine("Stale snapshot refused"); }
}
finally { demo.Delete(recursive: true); } // Only the demo discards its files.

sealed class OrderService(Edit.Order order) : IReceiver<Edit.SaveOrder>
{
    public int Writes { get; private set; }
    public ReceiverContract Contract => new(ReplaySafety.None);
    public EffectOutcome Apply(RequestKey key, Edit.SaveOrder save, CancellationToken token)
    {
        if (order.Revision != save.ExpectedRevision) throw new InvalidOperationException("Wrong revision");
        order = save.Value;
        Writes++;
        return EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, Edit.SaveOrder save, CancellationToken token) =>
        new(Apply(key, save, token));
}
```

```text
A Completed revision=5
B Completed revision=6
A receipt=5 current=6 writes=2
Stale snapshot refused
```

### Storage assumptions

- Use `CreateIndexed` only with two new files. `OpenIndexed` checks the initial state, resource and model types. One row holds the committed state and any outstanding plan, available through `Pending`. Historical results use indexed lookups by ID. Storage grows with the number of IDs.
- An ordinary request commits twice. Each transaction conditionally advances the current row and the separate witness using their previous stamp. Completion inserts the receipt in the same transaction. Every admission and review gets a fresh identifier even when the business version stays the same. Equal values and forks from the same version remain distinguishable.
- The witness contains the SHA-256 of the current row including its identifier. Protect the freshness of this separate file. Restoring just the primary database to a coherent old snapshot causes reopening to fail. Simultaneous rollback, hostile edits and missing or spliced historical rows are outside this guarantee. A receipt checksum is verified on lookup. On failure stop and reconcile the authoritative storage with the receiver before continuing.
- Use one trusted local filesystem supporting SQLite atomic multi-file commits, DELETE journaling and FULL synchronization on both databases. WAL, shared network storage and multiple hosts are out of scope. Keep the witness outside primary backup restores. Never replace files while running or recovering, or discard SQLite recovery files.
- Use one owner per resource and stable private paths without hard links or aliases. Keep both `.owner` files under exclusive ownership and never remove active locks. Data is plaintext. Lossless JSON equality and the 16 MiB limit apply to the whole current row. Async calls still write synchronously. Physical power loss remains untested.

## Keep shipping when one warehouse loses a reply

Two warehouses have separate stocks. In the [sample](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/samples/Group/Program.cs), West ships order 17 and loses the reply. After reopening the files, East can ship order 18. West waits for reconciliation of order 17 without sending it again. A simulated external ledger lives in memory across the reopen.

```csharp
using Immutive.StateMachines;
using Group = Immutive.StateMachines.IndependentGroup<int, int, int>;

var stock = new Dictionary<string, int> { ["East"] = 8, ["West"] = 5 };
var release = new Operation<int, int, int>(
    new(0, (s, qty) => qty > 0 ? Decision<int, int>.Accept(s - qty, qty)
                              : Decision<int, int>.Reject("Positive quantity required"),
        s => s >= 0),
    "release/v1", new(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);
var warehouse = new Warehouse();
var demo = Directory.CreateTempSubdirectory();
var data = Path.Join(demo.FullName, "stock.db");
var witness = Path.Join(demo.FullName, "protected.db");
try
{
    using (var group = Group.Create(data, witness, stock, release, warehouse))
    {
        var first = group.Execute(new("East", "order-17", 0, 3), new("West", "order-17", 0, 2));
        Console.WriteLine($"East {first[0].Status}, West {first[1].Status}");
    }

    using (var group = Group.Open(data, witness, stock, release, warehouse))
    {
        var next = group.Execute(new("East", "order-18", 1, 1), new("West", "order-18", 0, 1));
        Console.WriteLine($"East {next[0].Status}, West {next[1].Status}");
        var west = group.For("West");
        Console.WriteLine($"West {west.Resume("order-17").Status}");
        if (group.Pending("West") is { } plan &&
            warehouse.Shipped.TryGetValue(plan.Key, out var shipment) && shipment.Units == plan.Effect)
        {
            var result = west.Resolve(new(plan.Key, plan.Version, Resolution.Applied, shipment.Receipt));
            Console.WriteLine($"West {result.Status}, units={result.State}, calls={warehouse.Calls}");
        }
    }
}
finally { demo.Delete(recursive: true); } // Only the demo discards its files.

sealed class Warehouse : IReceiver<int>
{
    public ReceiverContract Contract => new(ReplaySafety.None);
    public int Calls { get; private set; }
    public Dictionary<RequestKey, (int Units, string Receipt)> Shipped { get; } = [];

    public EffectOutcome Apply(RequestKey key, int units, CancellationToken token)
    {
        Shipped.Add(key, (units, $"shipment-{++Calls}"));
        return key.ResourceId == "West" ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int units, CancellationToken token) =>
        new(Apply(key, units, token));
}
```

```text
East Completed, West Uncertain
East Completed, West Busy
West NeedsReview
West Completed, units=3, calls=3
```

West has three units left after a single shipment. East sent twice. West returned `Busy` for order 18 and never admitted it. Read the new version and decide whether to submit it after reconciliation. In a service, require an authoritative shipment record matching the resource, request ID and quantity. Leave the request pending if the evidence is unavailable.

### Choosing requests to group

- **Keep requests that draw from the same stock or limit on one resource.** Giving one unit two independent names allows two withdrawals. The application must establish independence, including external effects. Transfers requiring all items to succeed are out of scope.
- Use two new files under the indexed storage assumptions above. Keep one owner, operation, receiver and fixed roster. `Open` checks each initial state and head, so startup cost grows with the resource count. Rolling back both files defeats detection.
- Submit ready items as `(resource, request ID, expected version, input)`. IDs are local to each resource. Unknown or repeated resources throw before dispatch. Business rejections and stale versions produce individual results. Overlapping writes return `Busy` across the group.
- Group execution is synchronous. One commit records all admitted plans, calls run in input order and a final commit saves the confirmed results. All results return together in input order. One slow call delays the first result. Include persistence and time spent on earlier calls in bound D.
- An unknown response allows later calls to proceed. A receiver exception stops dispatch, saves earlier confirmations and propagates. The remaining admitted items stay pending, including unsent work. If the receiver contract changes, even a `Conflict` can have a saved plan. After a persistence error dispose and reopen the entire pair and inspect `Pending` and `Current` for each resource.
- A repeated pending submission in a group only returns its status. Use individual `For(id).Resume` or `ResumeAsync` to evaluate retry safety. Use `RequestReview` to stop retries and `Resolve` with independent evidence.

## Reproducing a counterexample as a test

`Immutive.StateMachines.Testing.ReplayExplorer.Explore` runs shorter sequences first, given the operation, the declared contract and the simulated actual behavior. It reloads the journal between attempts and probes whether B is blocked. See the [search](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/Integration/Search.cs) and the [generated regression](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/Generated/ReplayRegression.cs).

- At most three attempts with nondecreasing times from 0, 23, 24 and 48 hours exercise request loss, reply loss and confirmation. With truthful 24-hour retention, 111 traces yield 17 completions, 60 reviews and 34 unresolved traces. With 72 hours, 147 traces yield 49 completions and 98 unresolved traces. Early stops prune the tree. Counts are not probabilities.
- Claiming 72 hours of retention with an actual 24 hours yields a shortest two-call violation in this set. Lose a reply after applying the effect and retry at 24 hours. Compile the output of `GenerateRegression` to show how correcting the declaration prevents the duplicate for both dispensing and additive imports.
- Exploration models immediate arrivals for the selected input and times. `WithinBounds` applies only to that set. An exhausted budget returns `BudgetExceeded` and an inapplicable input returns `RejectedInput`. A separate counterexample has identical revisions and summary counts, yet the number of paid and shipped items can be 2 or 0 if the populations differ. Aggregate counts alone cannot establish shared identity.

## Repeating short transitions

If measurements show that call overhead matters, put the decision in a small value type. `Step` applies the same checks. No initial value is retained, so the first value is checked on the first call.

```csharp
using Immutive.StateMachines;

var rule = new CounterRule();
Console.WriteLine(rule.Step(2, 1).State);

readonly struct CounterRule : ITransitionRule<int, int>
{
    public bool IsValid(int count) => count is >= 0 and <= 3;
    public Decision<int> Decide(int count, int delta) => delta is -1 or 1
        ? Decision<int>.Accept(count + delta)
        : Decision<int>.Reject("Use +1 or -1.");
}
```

```text
3
```

## Verification and performance

Use .NET 10 SDK and Python 3.10+ to verify a source build, verify the bundled package or measure again. The optional fourth command requires Z3 and an Immutive checkout for the analyzers.

```sh
python3 -B verify.py
python3 -B verify.py --package packages/Immutive.StateMachines.0.1.0-alpha.5.nupkg
python3 -B verify.py --measure artifacts/measurements
python3 -B verify.py --z3 z3 --repo /path/to/Immutive
```

Clean restores check the packaged DLL against the running copy, all six bilingual examples, deliberate compile errors, cancellation, exceptions, journal rebuild and regeneration and execution of a regression. File tests include two forced kills and ten reopens. Callback tests include 10 process kills and 30 fresh launches. Alpha 1 includes three exits and six fresh launches.

- [Symbolic checks](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/analysis/Proof/README.md) with Z3 4.13.3 cover delays and both arrival orders. All 504 exported C# decisions matched independent queries. This does not establish physical behavior or arbitrary C# correctness.
- [Static checks](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/analysis/Static/README.md) caught four injected clock reads and five mutable references. Purity could not verify the return types of the four typed decisions. An analysis-only tuple projection agreed on 271 examples, which does not prove the original signatures.

### Grouping independent requests in alpha 5

We compared individual and grouped calls with the same storage on Linux x64, .NET SDK 10.0.405, runtime 10.0.16 and SQLite 3.46.1. Each case rotated execution order over 42 trials, starting with every item ready. First and last return times, throughput and managed allocations on the calling thread are medians. Job percentiles pool the waits across trials. The simulated receiver always confirms. Queueing, setup and real communications are excluded. [Method](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/GroupCost/README.md) · [5,964 observations](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/evidence/group-cost.csv) · [Summary](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/evidence/group-cost-summary.csv)

| Jobs | Last call delay | Mode | Commits | First ms | All ms | Job p50 / p95 ms | Jobs/s | B/job |
|---:|---:|---|---:|---:|---:|---:|---:|---:|
| 1 | 0 ms | Serial | 2 | 10.132 | 10.132 | 10.132 / 12.053 | 98.7 | 9464 |
| 1 | 0 ms | All | 2 | 10.091 | 10.091 | 10.091 / 12.673 | 99.1 | 9504 |
| 2 | 0 ms | Serial | 4 | 11.94 | 23.823 | 18.581 / 29.178 | 83.95 | 9464 |
| 2 | 0 ms | All | 2 | 12.878 | 12.878 | 12.878 / 18.203 | 155.32 | 10080 |
| 8 | 0 ms | Serial | 16 | 12.871 | 105.977 | 62.824 / 120.293 | 75.49 | 9464 |
| 8 | 0 ms | All | 2 | 14.655 | 14.655 | 14.655 / 22.547 | 545.88 | 10000 |
| 32 | 0 ms | Serial | 64 | 11.029 | 348.171 | 196.673 / 424.61 | 91.91 | 9492 |
| 32 | 0 ms | Groups of 8 | 8 | 12.847 | 52.351 | 32.652 / 72.412 | 611.27 | 10028 |
| 32 | 0 ms | All | 2 | 16.99 | 16.99 | 16.99 / 29.312 | 1883.54 | 9960 |
| 8 | 50 ms | Serial | 16 | 13.994 | 158.961 | 64.754 / 165.043 | 50.33 | 9464 |
| 8 | 50 ms | Groups of 4 | 4 | 14.794 | 81.841 | 48.268 / 92.794 | 97.75 | 10026 |
| 8 | 50 ms | All | 2 | 66.483 | 66.483 | 66.483 / 74.753 | 120.33 | 10000 |

- A single request has no collection delay and costs an extra 40 B through the group API. Use individual calls for interactive work.
- At 32 items the median speedup over the paired serial run was 21.64×, with the first result about 6 ms later. This suits throughput-oriented imports.
- With a 50 ms delay on the last call, groups of four return the first result in about 15 ms. All eight take about 66 ms together. Separate slow or failure-prone devices. Useful group sizes depend on data and receiver latency.
- We checked 16 combinations against a [handwritten reference](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/GroupContracts/Program.cs), [exceptions and contention](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/GroupEdges/Program.cs), [13 forced process exits and four mismatched file pairs](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/GroupCrash/check.py). Physical power loss, arbitrary external systems and comparison against custom handwritten batch storage remain untested.

### Restart with two million IDs

The following results come from [alpha 4](https://github.com/Immutive/Immutive/blob/c4449f130217c70846d2e3bfec0b63700bf05942ad26fbe4b8b35da720940909/docs/experiments/state-machines/README.md). Regular verification on alpha 5 reruns a small restart test.

Measured on Linux x64, .NET SDK 10.0.405, runtime 10.0.16 and SQLite 3.46.1. [Raw data](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/evidence/indexed-scale.csv) · [Summary](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/evidence/indexed-summary.csv) · [Consumer](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/IndexedScale/Program.cs).

| Closed IDs | Full replay | Indexed first open | Indexed warm open | Indexed rows |
| ---: | ---: | ---: | ---: | ---: |
| 128 | 3.10 ms | 410 ms | 0.367 ms | 2 |
| 100,000 | 1.57 s | 412 ms | 0.427 ms | 2 |
| 2,000,000 | 31.43 s | 371 ms | 0.503 ms | 2 |

- Each integer workload ends with one pending request. Checks cover restored state and pending plan, first, middle and last receipts, review and the next operation. Measurements cover opening, binding and reading current state and pending plan. The first sample is the first open inside a new process excluding process launch. Warm indexed time is the median of seven opens. Full replay is a single warm run. Tiered compilation was disabled. OS caches were left intact. First use includes JIT and JSON setup costs.
- At two million IDs full replay reads 4,000,002 records, about 1.57 GB. The indexed pair occupies about 901 MB. The head query has zero full-scan steps, 14 SQLite VM steps and 879 B returned. This count excludes physical I/O, schema access and SQLite recovery files. Larger states and plans require correspondingly larger reads. Recovery of an interrupted SQLite transaction can add time.
- Warm managed allocation on the measuring thread was about 6.32 GB for full replay and 9,224 B indexed. Estimated managed memory remaining after GC was about 253 MB and 2.2 KB respectively. SQLite native allocations and OS caches are excluded. Three historical lookups took about 11 µs from the rebuilt in-memory index and 166 µs from SQLite.

### Failure and handwritten comparison

- [Crash tests](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/IndexedCrash/check.py) cover 11 forced stops, eight mismatched snapshots and the counterexample where rolling back both files hides B. Separate processes reopen the store. An unresolved request blocks other work until its outcome can be established.
- The [handwritten counter](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/IndexedCost/Counter.cs) and API share the same persistence implementation and simulated receiver. Both recovered from eight injected interruptions. Each ordinary request took two commits with two conditional updates to each of the head and witness and one receipt insert. These numbers isolate the runner overhead with shared storage.
- In [eight pairs per case](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/evidence/indexed-cost-summary.csv) confirmation took 13.88 ms handwritten and 14.88 ms with the API. Lost reply and replay took 14.72 and 14.29 ms. Median paired ratios were 1.08× and 1.00× respectively. Normal batches use 16 jobs per resource, with about 9.45 KB managed allocations per job on each side. Synchronous persistence is expensive. The earlier [alpha 3 results](https://github.com/Immutive/Immutive/blob/b930af7179e1b490969f32ea442a852f5ce09e994e7a0169e6a6b131de050a13/docs/experiments/state-machines/README.md) used different storage guarantees.
- [Replay analysis](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/analysis/Proof/README.md) covers timing and receiver assumptions. File freshness and the SQLite implementation remain outside the Z3 model.

### Reproduction

Normal `verify.py` uses a 128-ID smoke test. Allow at least 4 GB free for the larger run. This script constructs actual JSON records and ID indexes in bulk. [Preparation](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/evidence/indexed-fixtures.txt) for two million receipts took about 63 seconds. That excludes individual external operations and per-request commits. Temporary datasets are removed after measurement.

```sh
dotnet build tests/IndexedScale -c Release
python3 -B tests/IndexedScale/measure.py tests/IndexedScale/bin/Release/net10.0/IndexedScale.dll artifacts/large
dotnet build tests/IndexedCost -c Release
DOTNET_TieredCompilation=0 dotnet tests/IndexedCost/bin/Release/net10.0/IndexedCost.dll --measure > artifacts/cost.csv
python3 -B tests/IndexedCost/summarize.py artifacts/cost.csv
```
