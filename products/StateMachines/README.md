# Immutive.StateMachines

[日本語](README.ja.md) · .NET 10 · 1.0.0-rc.1 · release candidate

Define transitions once in ordinary C# to handle concurrent events, issue commands and check for counterexamples.

[Run four workflows](samples/Workflows/README.md) · [API and troubleshooting](API.md) · [Verification and performance](#verification-and-performance)

## Keep the last value when a limit is exceeded

Send 1, 1, 0 and −1 to a counter limited to 0 through 3. The second event exceeds the limit. The third is invalid in its own right. The value stays at 3 after both. Check that notifications are issued only on reaching the limit.

```csharp
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Decision;

var transition = new Transition<int, int, string>(
    initial: 2,
    decide: (count, delta) => delta switch
    {
        1 when count == 2 => Accept(3, "Limit reached"),
        1 or -1 => Accept(count + delta),
        _ => Reject("Use +1 or -1.")
    },
    isValid: count => count is >= 0 and <= 3);

var counter = transition.Start();
foreach (var delta in new[] { 1, 1, 0, -1 })
{
    var result = counter.Handle(delta);
    Console.WriteLine($"v{result.Version} {result.State} {result.Error ?? "OK"}");
    foreach (var command in result) Console.WriteLine(command);
}

var model = transition.Explore([-1, 0, 1], maxStates: 4);
var check = model.EveryStep((before, delta, step) => before + delta == 3 && delta == 1
    ? step.Accepted && step.Commands is ["Limit reached"]
    : step.Commands.IsEmpty);
Console.WriteLine(check.Verdict);
```

```text
v1 3 OK
Limit reached
v1 3 Invalid target state.
v1 3 Use +1 or -1.
v2 2 OK
Satisfied
```

`Transition` is an immutable definition with an initial state and a pure decision. Each `Start()` creates an independent `StateMachine`. Its `Handle` returns the decision and commands together. Both the first and last events succeed, with one command and zero commands respectively. The two rejections leave the version unchanged.

- When you can ignore rejections, use `foreach (var command in counter.Handle(delta))` directly. The caller decides when and in what order to run commands. Enumerating twice reads the same commands twice.
- Read `counter.Current` once for a consistent state and version. Accepted versions give the commit order. Concurrent callers can consume results in a different order. There is no delivery queue. Discarding a result or losing the process can lose commands.
- Use `transition.Step(state, delta)` to keep your own state or `Transition<S,E>` if no commands are needed. [Reports and device control](samples/Commands/README.md) model pending work and delayed replies as events.

| Situation | Result and action |
| --- | --- |
| Invalid initial state | The constructor throws `ArgumentException`. Check the initial value and invariant. |
| Invalid source | `Invalid source state.` The original invalid value is returned. Restore a valid snapshot. |
| Domain rejection | The reason passed to `Reject` is returned. Correct the input. |
| Invalid proposal | `Invalid target state.` The source is retained. |
| Rule returned `default` | `InvalidOperationException`. Return `Accept` or `Reject` on every path. |

Omitting `isValid` disables state constraints. Use non-null types and deeply immutable states, inputs and effect descriptions. Keep decisions and predicates pure. Mutations of shared references cannot be detected automatically or undone. Exceptions propagate to the caller.

The [bookings example](samples/Constrained/README.md) uses generated Invariants checks. It also checks for refusals while seats are available and for missing display updates.

## Check a state machine

An edit between approval and publication exposes a stale approval. The [report example](samples/Verification/Program.cs) introduces that error, finds the shortest counterexample `Approve → Edit → Publish` and replays it against both versions. Rejecting everything would satisfy the prohibition, so the example also checks that publication is possible.

Here `EveryStep` checks that a notification is issued exactly once when required. Checking each issued command with `EveryCommand` alone would miss omissions. `model.CanReach(s => s == 0)` returns `Satisfied` with the shortest trace `[-1, -1]`. An undecided question at a limit returns `Inconclusive`. Your application need not call the checker.

The [booking example](samples/Verification/Booking.cs) stays within capacity yet can get stuck when full. See [finite model checking](API.md#finite-model-checking) for assumptions, trace interpretation and limits.

## Keep redo available when a save falls through

If your application already validates input, pass the accepted values directly to `History<T>`. Undo the change to 12, then propose 8 from the previous value of 10.

```csharp
using Immutive.StateMachines;

var edits = new History<int>(10, capacity: 20);
edits = edits.Record(12);
if (edits.Move(-1) is { } undo) edits = undo;

var proposal = edits.Record(8);
Console.WriteLine($"{edits.Current} {edits.CanRedo}");
Console.WriteLine($"{proposal.Current} {proposal.CanRedo}");
```

```text
10 True
8 False
```

The original history can still redo 12. Assign `edits = proposal` only after a successful save. That branch drops the path to 12. History lives in memory. The application handles persistence and reversal of external operations. See [equal values, capacity and revisions](API.md#edit-history).

## Run and install

Download `Immutive.StateMachines.1.0.0-rc.1.nupkg` from [GitHub Releases](https://github.com/Immutive/Immutive/releases/tag/statemachines/v1.0.0-rc.1) into an empty directory. Compare its SHA-256 with the entry in `release.json`. If you have already built the same version locally, set `NUGET_PACKAGES` to a new directory before restoring.

To try the counter above in a fresh .NET 10 project, substitute the absolute download directory for `/path/to/packages`. After adding the package, replace `Program.cs` with the counter example and run `dotnet run --no-restore`. The last line should be `Satisfied`.

```sh
dotnet new console -n CounterApp -f net10.0 --no-restore
cd CounterApp
dotnet add package Immutive.StateMachines --version "[1.0.0-rc.1]" --source /path/to/packages
```

In an existing project, run only the last line. Keep the directory available as a NuGet source for future clean restores. There are no additional NuGet dependencies. The indexed and warehouse samples and full verification require Linux with libsqlite3.so.0 (SQLite 3.37+). Square brackets pin the exact package version.

In the [source checkout](https://github.com/Immutive/Immutive/tree/main/products/StateMachines), open `products/StateMachines` and run `dotnet pack src/Immutive.StateMachines -c Release` with .NET SDK 10.0.405 or a later patch in the 10.0.4xx feature band. The last two examples also require Linux and SQLite 3.37 or later.

```sh
dotnet run --project samples/Counter -c Release
dotnet run --project samples/Commands -c Release
dotnet run --project samples/Edits -c Release
dotnet run --project samples/Verification -c Release
dotnet run --project samples/Operations -c Release
dotnet run --project samples/Recovery -c Release
dotnet run --project samples/Local -c Release
dotnet run --project samples/Independent -c Release
dotnet run --project samples/Indexed -c Release
dotnet run --project samples/Group -c Release
```

`Counter` prints four event results, one notification and a verdict. `Commands` exercises reporting and device control. `Edits` prints the current and proposed values with their redo flags. `Operations` exercises editing an order line, dispensing from a device, importing a batch and publishing a report. Each example checks the normal and lost-reply paths, rejection without dispatch and repeat submissions. All four use the same `ReconcileFromFile` procedure to verify an external receipt and check that the dispatch count stays at one after reopening.

**With only the nupkg**, extract it into a new writable folder. Keep [Directory.Build.props](Directory.Build.props) alongside `samples`. The archive omits feed settings. In the extracted folder, restore from the directory containing the original nupkg. Repeat the restore for each sample you use and run it with `--no-restore`.

```sh
dotnet restore samples/Workflows --source /path/to/packages
dotnet run -c Release --no-restore --project samples/Workflows -- grid first-plan new 20 1 5
```

## When the device stops responding

The device dispenses 3 of 8 units and its reply is lost. It remembers each key for 24 hours. At 23 hours we retry, at 24 or 48 we stop. No real device is involved. [Device.Decide](samples/Operations/Business.cs) checks the guard and quantity and proposes the new stock and dispense command. Include that source file in the same project to run this program.

```csharp
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Operations;

var transition = new Transition<Device.Station, Device.Release, Device.Dispense>(
    new(8), Device.Decide, s => s.Stock >= 0);
var release = transition.AsOperation("release/v1",
    new Assumptions(TimeSpan.FromHours(48), TimeSpan.Zero, RecoveryWithinWindow: true));

foreach (int hours in new[] { 23, 24, 48 })
{
    var device = new Simulator();
    using var journal = new OperationJournal<Device.Station, Device.Release, Device.Dispense>(
        "station-1", transition.Initial);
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

- A transition used with `Operation` must issue exactly one command on acceptance. `Operation` uses the same decision for synchronous and asynchronous execution and exploration. A different count throws before recording or sending. Editing and reporting allow repeated writes with the `SameOutcome` contract. Dispensing and additive imports use `AtMostOnce` to forbid even a second identical write.
- Pass a stable logical ID, source version and input to `Execute` or `ExecuteAsync`. `Rejected` creates no entry or dispatch. Acceptance records one unresolved plan per resource before sending. The journal writes synchronously. Receivers can suspend. Each call makes at most one attempt.
- `Resume` and `ResumeAsync` reuse the saved plan without rerunning its decision. In automatic recovery a `Confirmed` response and a successful completion append establish `Completed` and advance the current state and version. `Resume("A")` returns A's historical receipt. After 8 → 5 → 2, A still reports 5 and `runner.Current.State` is 2.
- `Conflict` can indicate a version, payload, definition or contract mismatch. `NotFound` means the ID has no record. Both and `Busy` have `HasState` false. Check the authoritative log and current snapshot before interpreting a missing record.
- Exceptions and cancellation propagate. A token already cancelled at entry leaves no record. After execution starts, a request can remain pending even if cancellation occurs before dispatch. After dispatch the effect may have happened. Recover the same ID from the latest log. A positive receipt wins over late cancellation. `NeedsReview` is terminal for automatic recovery and blocks new work. Reconcile externally before proceeding. The file example below demonstrates the review procedure.

### Matching assumptions to guarantees

`release.Analyze(device.Contract)` checks the declaration against the requirement. Let W be the maximum time to a retry decision, D the maximum time from a decision to atomic application and R the retention period starting at the first application. To cover the full window, **R > W + D**. The key expires at equality. `RequiredRetention` gives W + D + 1 tick if representable. D includes local suspension, initial logging and network delays.

- By default each retry is restricted to a safe interval. `CanReplay` checks elapsed time E against 0 ≤ E ≤ W and E < R − D. Unknown retention or delay disables reliance on deduplication. `Idempotent` only works with `SameOutcome` when even late writes and secondary effects are harmless.
- `CoversWindow` is true if the entire configured window is safe for retries. `CompletionSupported` additionally assumes the host can resume, communicate reliably and persist the result within that window. `Bind(..., requireAutomaticCompletion: true)` rejects insufficient contracts before dispatch with a `Limitation` message. That would reject the 24-hour receiver here. Actual compliance and the time of recovery cannot be established from declarations alone.
- `OperationJournal` defaults to memory. For custom storage supply an `append` callback that atomically persists one record before returning and the entire `history` from the same starting value. Reopen the authoritative log after a write exception. [Restart tests](https://github.com/Immutive/Immutive/tree/main/products/StateMachines/tests/RestartV2) kill processes between writes. Torn media and physical power failures are outside this test.
- Use one owner and one log per resource across all processes. Runners share one live journal. Never truncate history or reuse IDs. Preserve value equality of states, inputs and effects through storage. Change the definition ID for changes in rules, device identity or encoding. Resolve pending work under its original definition. History grows linearly with accepted requests.
- Key and effect must be atomic on a deduplicating receiver. Hidden duplicate sends must be excluded and elapsed time must never be underestimated across restarts. A negative interval is rejected, but `TimeProvider.System` alone cannot prevent clock skew. Hardware interlocks and guard checks at the time of motion remain the receiver's responsibility.
- The default `transition.AsOperation("v1")` requires `AtMostOnce` and stops automatic replay after a lost reply. With explicit bounds, `LastSafeRetry` gives the maximum permitted elapsed time since the original intent timestamp, inclusive. A null value means review is required.

## Reopen the file and resolve an uncertain request

In [this example](samples/Local/Program.cs), a device dispenses 3 of 8 units and loses the reply. The host reopens its file, freezes retries and consults the device's independent records before dispensing one more unit. The simulated device lives in memory.

```csharp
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
```

```text
Uncertain
NeedsReview
Completed stock=5
Completed stock=4 writes=2
```

- Inspect `journal.Pending` without sending anything. Call `RequestReview(key, version)` to freeze automatic retries. An expired replay can also lead to `NeedsReview`. Read the latest published state from `Current`.
- `Resolve(evidence)` checks the resource, request ID and source version before recording a conclusion and reference. `Applied` commits the proposal. `NotAppliedAndFenced` keeps the source and returns `NotApplied`. Both close the ID and advance the version by one. Repeating identical evidence returns the original receipt. Contradictory evidence yields `Conflict`. Look up the reference with `journal.FindResolution("A")`.
- The application must authenticate the external record, match the payload and rule out harmful late arrivals. A negative result requires proof that the effect never happened and can no longer happen. An empty lookup, timeout or silence leaves the request pending. The [multi-process test](https://github.com/Immutive/Immutive/tree/main/products/StateMachines/tests/Disk) records a receiver-side block on that key first.
- `CreateFile` only creates a new file. `OpenFile` requires the original file, matching resource, model types and assemblies, and starting value. Replacing a file after a failed open can cause duplicates. The demo alone deletes its temporary data. Keep one stable protected path per real resource and dispose after all work finishes.
- Files contain plaintext. Each strict JSON record has a 16 MiB limit and a round-trip equality check before writing. Equality must capture all business-relevant data. Keep secrets out of evidence references. Every append and reopen calls `Flush(true)`. This requires a single owner honoring file exclusion, a durable directory entry and storage that honors flushes.
- Partial records, checksum failures and invalid sequences stop recovery without truncation. SHA-256 cannot protect against deletion of whole trailing records, rollback or deliberate modification. A test demonstrates that a complete version 1 prefix still opens after version 2 exists. Keep the application stopped until the authoritative log is established. Physical power loss and multi-host ownership remain outside this test.

## Restart without replaying history

Change a line quantity from 2 to 3 with A and back to 2 with B. A still reports order revision 5, while the latest order is revision 6. Opening the old copy with the current witness fails. Include [the decision code](samples/Operations/Business.cs) in the same project.

This example uses Linux with system SQLite 3.37 or newer (`libsqlite3.so.0`). **Restoring both the data and its witness together defeats rollback detection.** The sample runs in a temporary directory with simulated orders.

```csharp
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Operations;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<Operations.Edit.Order, Operations.Edit.Change, Operations.Edit.SaveOrder>;

var initial = new Edit.Order(4, 50, new(5, new(2, 10), new(1, 5)));
var edit = new Operation<Edit.Order, Edit.Change, Edit.SaveOrder>(
    new(initial, Edit.Decide), "edit/v1");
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

Two warehouses have separate stocks. In the [sample](samples/Group/Program.cs), West ships order 17 and loses the reply. After reopening the files, East can ship order 18. West waits for reconciliation of order 17 without sending it again. A simulated external ledger lives in memory across the reopen.

```csharp
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Group = Immutive.StateMachines.Recovery.IndependentGroup<int, int, int>;
using static Immutive.StateMachines.Decision;

var stock = new Dictionary<string, int> { ["East"] = 8, ["West"] = 5 };
var release = new Operation<int, int, int>(
    new(0, (s, qty) => qty > 0
        ? Accept(s - qty, qty)
        : Reject("Positive quantity required"), s => s >= 0),
    "release/v1");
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

[Two independent counters](samples/Independent/Program.cs) use separate journals and `Task.WhenEach` to consume results in completion order. East can commit twice while West stalls. The default `ApplyAsync` calls synchronous `Apply` inline. Implement asynchronous I/O for real waits and bound concurrency. A `CancellationTokenSource` deadline requests cooperative cancellation. The device may continue running and the effect may already have occurred.

## Reproducing a counterexample as a test

`Immutive.StateMachines.Testing.ReplayExplorer.Explore` runs shorter sequences first, given the operation, the declared contract and the simulated actual behavior. It reloads the journal between attempts and probes whether B is blocked. See the [search](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/Integration/Search.cs) and the [generated regression](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/Generated/ReplayRegression.cs).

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
        ? Decision.Accept(count + delta)
        : Decision.Reject("Use +1 or -1.");
}
```

```text
3
```

## Verification and performance

Run these commands in the checkout's `products/StateMachines` directory, which contains [verify.py](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/verify.py) and its test data. Use the SDK above and Python 3.10+ to verify a source build, verify the local package or measure again. The optional fourth command requires Z3 and an Immutive checkout for the analyzers.

```sh
python3 -B verify.py
python3 -B verify.py --package packages/Immutive.StateMachines.1.0.0-rc.1.nupkg
python3 -B verify.py --measure artifacts/measurements
python3 -B verify.py --z3 z3 --repo /path/to/Immutive
```

The verifier restores the package into new projects, compares the loaded DLL, checks the bilingual examples and type errors, exercises recovery and cancellation, and runs the generated regression test. Linux runs all seven programs shown here and the SQLite failure tests.

- [Upgrade checks](https://github.com/Immutive/Immutive/tree/main/products/StateMachines/tests/Upgrade) read two confirmed requests and one lost reply from an older file, distinguishing historical receipts from the latest state. Pack a trusted copy of the [beta source](https://github.com/Immutive/Immutive/tree/36fef220bc986afcd274f8f60bd410b9677cb7a570a7b6a339c50de3b1a60773/products/StateMachines) separately and run `python3 -B verify.py --upgrade-from /path/to/Immutive.StateMachines.0.1.0-beta.1.nupkg` to write with the beta, then read with the migrated, rebuilt app. You can also use a 0.1.0-rc.3 or 0.1.0-rc.4 package as the source. Swapping DLLs is unsupported. Linux also checks indexed storage. Review the [upgrade requirements](API.md) before deploying.
- [Workflow checks](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/Workflows/Checks.cs) kill a child process after publication in each of the four domains and recover using the receipt for that request. Physical devices and power loss remain untested.
- [Admission and replay](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/Assumptions/README.md) compare the implementation with independent models across 10,000 command sequences and 1,008 timing cases. [Z3 checks](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/analysis/Proof/README.md) cover a mathematical model of delivery order and delay and compare 504 runtime decisions.
- [Compile-time checks](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/analysis/Static/README.md) use Immutability and Purity to detect mutable references and clock reads. Purity of the typed decisions from an external assembly remains unverified. Code generation is limited to regression tests for observed counterexamples.
- [Performance and trade-offs](PERFORMANCE.md) compares equivalent handwritten checks, storage choices and limits of the measurements.

This development build targets single-owner .NET 10 applications. Distributed consensus, atomicity across multiple effects, automatic journal pruning and automatic storage migration are outside its scope. Resolve outstanding requests with their original version and test migration before upgrading, including to a stable release.
