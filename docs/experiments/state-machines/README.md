# Immutive.StateMachines

[日本語](README.ja.md) · .NET 10 · 0.1.0-alpha.3 · local preview

Define a decision once in ordinary C# and recover a lost reply only when the receiver’s guarantees allow a safe retry.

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

Use the .NET 10 SDK. Run the following commands from the extracted ZIP. With a [source checkout](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines), first run `dotnet pack src/Immutive.StateMachines -c Release` to create the package in `packages`.

```sh
dotnet run --project samples/Counter -c Release
dotnet run --project samples/Operations -c Release
dotnet run --project samples/Recovery -c Release
dotnet run --project samples/Local -c Release
```

The first program prints the four lines above. The second exercises editing an order line, dispensing from a device, importing a batch and publishing a report. Each example checks the normal and lost-reply paths, rejection without dispatch and repeat submissions. All four use the same `ReconcileFromFile` procedure to verify an external receipt and check that the dispatch count stays at one after reopening.

For an existing .NET 10 project, replace `/path/to/packages` with the absolute directory containing the nupkg. Keep the directory available as a NuGet source for future clean restores. The package has no external dependencies.

```sh
dotnet add package Immutive.StateMachines --version 0.1.0-alpha.3 --source /path/to/packages
```

## When the device stops responding

The device dispenses 3 of 8 units and its reply is lost. It remembers each key for 24 hours. At 23 hours we retry, at 24 or 48 we stop. No real device is involved. [Device.Decide](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/samples/Operations/Business.cs) checks the guard and quantity and proposes the new stock and dispense command. Include that source file in the same project to run this program.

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
- `OperationJournal` defaults to memory. For custom storage supply an `append` callback that atomically persists one record before returning and the entire `history` from the same starting value. Reopen the authoritative log after a write exception. [Restart tests](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/tests/RestartV2) kill processes between writes. Torn media and physical power failures are outside this test.
- Use one owner and one log per resource across all processes. Runners share one live journal. Never truncate history or reuse IDs. Preserve value equality of states, inputs and effects through storage. Change the definition ID for changes in rules, device identity or encoding. Resolve pending work under its original definition. History grows linearly with accepted requests.
- Key and effect must be atomic on a deduplicating receiver. Hidden duplicate sends must be excluded and elapsed time must never be underestimated across restarts. A negative interval is rejected, but `TimeProvider.System` alone cannot prevent clock skew. Hardware interlocks and guard checks at the time of motion remain the receiver's responsibility.
- The [alpha 1](https://github.com/Immutive/Immutive/blob/7189f3bdceba3ec8fb9c8347755c273cf1dd4498f30525b8610c875ac2fcb965/docs/experiments/state-machines/README.md) per-ID `DurableMachine` is retained for comparison. Use `Operation` for bounded replay, admission and resource state.

## Reopen the file and resolve an uncertain request

In [this example](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/samples/Local/Program.cs), a device dispenses 3 of 8 units and loses the reply. The host reopens its file, freezes retries and consults the device's independent records before dispensing one more unit. The simulated device lives in memory.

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
- The application must authenticate the external record, match the payload and rule out harmful late arrivals. A negative result requires proof that the effect never happened and can no longer happen. An empty lookup, timeout or silence leaves the request pending. The [multi-process test](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/tests/Disk) records a receiver-side block on that key first.
- `CreateFile` only creates a new file. `OpenFile` requires the original file, matching resource, model types and assemblies, and starting value. Replacing a file after a failed open can cause duplicates. The demo alone deletes its temporary data. Keep one stable protected path per real resource and dispose after all work finishes.
- Files contain plaintext. Each strict JSON record has a 16 MiB limit and a round-trip equality check before writing. Equality must capture all business-relevant data. Keep secrets out of evidence references. Every append and reopen calls `Flush(true)`. This requires a single owner honoring file exclusion, a durable directory entry and storage that honors flushes.
- Partial records, checksum failures and invalid sequences stop recovery without truncation. SHA-256 cannot protect against deletion of whole trailing records, rollback or deliberate modification. A test demonstrates that a complete version 1 prefix still opens after version 2 exists. Keep the application stopped until the authoritative log is established. Physical power loss and multi-host ownership remain outside this test.

## Reproducing a counterexample as a test

`Immutive.StateMachines.Testing.ReplayExplorer.Explore` runs shorter sequences first, given the operation, the declared contract and the simulated actual behavior. It reloads the journal between attempts and probes whether B is blocked. See the [search](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/tests/Integration/Search.cs) and the [generated regression](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/tests/Generated/ReplayRegression.cs).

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
python3 -B verify.py --package packages/Immutive.StateMachines.0.1.0-alpha.3.nupkg
python3 -B verify.py --measure artifacts/measurements
python3 -B verify.py --z3 z3 --repo /path/to/Immutive
```

Clean restores check the packaged DLL against the running copy, all four bilingual examples, deliberate compile errors, cancellation, exceptions, journal rebuild and regeneration and execution of a regression. File tests include two forced kills and ten reopens. Callback tests include 10 process kills and 30 fresh launches. Alpha 1 includes three exits and six fresh launches.

- [Symbolic checks](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/analysis/Proof/README.md) with Z3 4.13.3 cover delays and both arrival orders. All 504 exported C# decisions matched independent queries. This does not establish physical behavior or arbitrary C# correctness.
- [Static checks](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/analysis/Static/README.md) caught four injected clock reads and five mutable references. Purity could not verify the return types of the four typed decisions. An analysis-only tuple projection agreed on 271 examples, which does not prove the original signatures.

### Handwritten comparison

[800 pairs](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/evidence) on Linux x64, Xeon Platinum 8370C, SDK 10.0.405, runtime 10.0.16, Release, tiered compilation off, one logical CPU. Each case used five processes with four warm-up pairs and 16 measured pairs per process in alternating order. Times are median ns per operation. Ratios are medians of paired ratios.

| Case | Handwritten | API | Ratio |
| --- | ---: | ---: | ---: |
| Delegates, accepted | 2.95 | 13.23 | 4.56× |
| Delegates, mixed | 3.29 | 13.18 | 4.09× |
| Value rule, accepted | 3.12 | 3.54 | 1.08× |
| Value rule, mixed | 3.59 | 4.04 | 1.13× |
| Alpha 1 normal | 87.54 | 111.13 | 1.24× |
| Alpha 1 recovery | 103.44 | 139.00 | 1.37× |
| Alpha 3 construction | 69.31 | 156.71 | 2.08× |
| Alpha 3 sync | 405.52 | 384.58 | 0.95× |
| Alpha 3 recovery | 566.01 | 585.44 | 1.04× |
| Alpha 3 async, immediate | 446.88 | 431.56 | 0.96× |

- One million local steps and 50,000 alpha 1 single-slot jobs had no measured thread allocations. Alpha 3 exercises 192 requests on each of 32 resources. Both implementations retain request histories and receiver receipts. Recovery loses one reply and retries immediately. Across 6,144 jobs allocations were 2,085,120 B handwritten and 934,400 B in alpha 3. Construction alone added about 87 ns and 120 B per resource. Some paths still miss the 1.10× and no-extra-allocation target.
- A [separate comparison](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/study/README.md) shared a definition across resources with 64 jobs each. Actual suspension and resumption took about 809 ns in alpha 2, 592 ns in alpha 3 and 640 ns in the alpha 3 control. A single suspended job allocated 40 B more in alpha 3 than in that control. Network and scheduling delays are excluded.
- [Iterations](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/evidence/iterations) estimate the live index cost after restoring 1,024 completed IDs from a preloaded array of known length. Alpha 2 used 286,152 B. The full-record prototype used 332,504 B. Keeping the full plan only while pending reduced that to 116,480 B. Sizing the index from the count brought the [final implementation](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/evidence/study/summary.csv) to 66,693 B. These estimates exclude preloaded records and shared keys. The specialized handwritten control indexes the full record from each package.
- [Compressing the hand implementation too](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/evidence/study-compact/summary.csv) reduces each closed counter receipt to its source version, input and result. For 64 jobs sharing a definition the median sync costs were 242 ns handwritten and 322 ns in alpha 3 (1.30×, 60 extra B/job). Suspension took 523 and 559 ns (1.12×, 84 extra B/job). The compact control retained an estimated 40,065 B for 1,024 IDs. The generic library distinguishes rule assumptions and evidence as well. Share definitions for repeated work. For short computations alone, use the `Step` costs.
- [File measurements](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/evidence/disk-cost.csv) are separate medians of five trials with 128 integer requests each. Creation took 1.33 ms, confirmation 1.09 ms per request including two flushes, and reopening about 101 KB took 2.65 ms. Files stream without a pre-count. Results depend on storage. All timings exclude real hardware effects and network delays.
- [Counterexample search](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/evidence/search.txt), Z3 and analyzers stay outside normal execution. The alpha makes no API or storage compatibility promise.
