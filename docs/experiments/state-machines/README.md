# Immutive.StateMachines

[日本語](README.ja.md) · .NET 10 · 0.1.0-alpha.2 · local preview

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

Use the .NET 10 SDK. Run the following commands from the extracted ZIP. With a [source checkout](https://github.com/Immutive/Immutive/tree/spike/429-integrated-operations/docs/experiments/state-machines), first run `dotnet pack src/Immutive.StateMachines -c Release` to create the package in `packages`.

```sh
dotnet run --project samples/Counter -c Release
dotnet run --project samples/Operations -c Release
dotnet run --project samples/Recovery -c Release
```

The first program prints the four lines above. The second exercises editing an order line, dispensing from a device, importing a batch and publishing a report. Each example checks the normal and lost-reply paths, rejection without dispatch and repeat submissions.

For an existing .NET 10 project, replace `/path/to/packages` with the absolute directory containing the nupkg. Keep the directory available as a NuGet source for future clean restores. The package has no external dependencies.

```sh
dotnet add package Immutive.StateMachines --version 0.1.0-alpha.2 --source /path/to/packages
```

## When the device stops responding

The device dispenses 3 of 8 units and its reply is lost. It remembers each key for 24 hours. At 23 hours we retry, at 24 or 48 we stop. No real device is involved. [Device.Decide](https://github.com/Immutive/Immutive/tree/spike/429-integrated-operations/docs/experiments/state-machines/samples/Operations/Business.cs) checks the guard and quantity and proposes the new stock and dispense command. Include that source file in the same project to run this program.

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
- `Resume` and `ResumeAsync` reuse the saved plan without rerunning its decision. Only a `Confirmed` response and a successful completion append establish `Completed` and advance the current state and version. `Resume("A")` returns A's historical receipt. After 8 → 5 → 2, A still reports 5 and `runner.Current.State` is 2.
- `Conflict` can indicate a version, payload, definition or contract mismatch. `NotFound` means the ID has no record. Both and `Busy` have `HasState` false. Check the authoritative log and current snapshot before interpreting a missing record.
- Exceptions and cancellation propagate. Cancellation before admission records nothing. After dispatch the effect may have happened. Recover the same ID from the latest log. A positive receipt wins over late cancellation. `NeedsReview` is terminal for automatic recovery and blocks new work. Reconcile externally before proceeding. There is no manual resolution API yet.

### Matching assumptions to guarantees

`release.Analyze(device.Contract)` checks the declaration against the requirement. Let W be the maximum time to a retry decision, D the maximum time from a decision to atomic application and R the retention period starting at the first application. To cover the full window, **R > W + D**. The key expires at equality. `RequiredRetention` gives W + D + 1 tick if representable. D includes local suspension, initial logging and network delays.

- By default each retry is restricted to a safe interval. `CanReplay` checks elapsed time E against 0 ≤ E ≤ W and E < R − D. Unknown retention or delay disables reliance on deduplication. `Idempotent` only works with `SameOutcome` when even late writes and secondary effects are harmless.
- `CoversWindow` checks coverage. `CompletionSupported` additionally assumes the host can resume, communicate reliably and persist the result within that window. `Bind(..., requireAutomaticCompletion: true)` rejects insufficient contracts before dispatch with a `Limitation` message. That would reject the 24-hour receiver here. Actual compliance and the time of recovery cannot be established from declarations alone.
- `OperationJournal` defaults to memory. For restarts provide an `append` callback that atomically persists one record before returning and the entire `history` from the same starting value. Reopen the authoritative log after a write exception. [Restart tests](https://github.com/Immutive/Immutive/tree/spike/429-integrated-operations/docs/experiments/state-machines/tests/RestartV2) kill processes between writes. Torn media and physical power failures are outside this test.
- Use one owner and one log per resource across all processes. Runners share one live journal. Never truncate history or reuse IDs. Preserve value equality of states, inputs and effects through storage. Change the definition ID for changes in rules, device identity or encoding. Resolve pending work under its original definition. History grows linearly with accepted requests.
- Key and effect must be atomic on a deduplicating receiver. Hidden duplicate sends must be excluded and elapsed time must never be underestimated across restarts. A negative interval is rejected, but `TimeProvider.System` alone cannot prevent clock skew. Hardware interlocks and guard checks at the time of motion remain the receiver's responsibility.
- The [alpha 1](https://github.com/Immutive/Immutive/blob/7189f3bdceba3ec8fb9c8347755c273cf1dd4498f30525b8610c875ac2fcb965/docs/experiments/state-machines/README.md) per-ID `DurableMachine` is retained for comparison. Use `Operation` for bounded replay, admission and resource state.

## Reproducing a counterexample as a test

`Immutive.StateMachines.Testing.ReplayExplorer.Explore` runs shorter sequences first, given the operation, the declared contract and the simulated actual behavior. It reloads the journal between attempts and probes whether B is blocked. See the [search](https://github.com/Immutive/Immutive/tree/spike/429-integrated-operations/docs/experiments/state-machines/tests/Integration/Search.cs) and the [generated regression](https://github.com/Immutive/Immutive/tree/spike/429-integrated-operations/docs/experiments/state-machines/tests/Generated/ReplayRegression.cs).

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
python3 -B verify.py --package packages/Immutive.StateMachines.0.1.0-alpha.2.nupkg
python3 -B verify.py --measure artifacts/measurements
python3 -B verify.py --z3 z3 --repo /path/to/Immutive
```

Clean restores check the packaged DLL against the running copy, all three bilingual examples, deliberate compile errors, cancellation, exceptions, journal rebuild and regeneration and execution of a regression. Alpha 2 includes 10 process kills and 30 fresh launches. Alpha 1 includes three exits and six fresh launches.

- [Symbolic checks](https://github.com/Immutive/Immutive/tree/spike/429-integrated-operations/docs/experiments/state-machines/analysis/Proof/README.md) with Z3 4.13.3 cover delays and both arrival orders. All 504 exported C# decisions matched independent queries. This does not establish physical behavior or arbitrary C# correctness.
- [Static checks](https://github.com/Immutive/Immutive/tree/spike/429-integrated-operations/docs/experiments/state-machines/analysis/Static/README.md) caught four injected clock reads and five mutable references. Purity could not verify the return types of the four typed decisions. An analysis-only tuple projection agreed on 271 examples, which does not prove the original signatures.

### Handwritten comparison

[All 800 pairs](https://github.com/Immutive/Immutive/tree/spike/429-integrated-operations/docs/experiments/state-machines/evidence) were recorded on Linux x64, Xeon Platinum 8370C, SDK 10.0.405, runtime 10.0.16, Release, tiered compilation disabled and one logical CPU. Each case used five processes with four warm-up pairs and 16 measured pairs per process in alternating order. Times are median ns per operation. Ratios are medians of paired ratios.

| Case | Handwritten | Alpha | Ratio |
| --- | ---: | ---: | ---: |
| Delegates, accepted | 2.76 | 12.69 | 4.65× |
| Delegates, mixed | 3.23 | 12.96 | 3.95× |
| Value rule, accepted | 2.82 | 3.29 | 1.14× |
| Value rule, mixed | 3.16 | 3.70 | 1.16× |
| Alpha 1 normal | 77.83 | 102.10 | 1.33× |
| Alpha 1 recovery | 93.65 | 126.32 | 1.36× |
| Alpha 2 construction | 60.69 | 186.55 | 2.98× |
| Alpha 2 sync | 435.25 | 552.04 | 1.24× |
| Alpha 2 recovery | 563.36 | 748.98 | 1.33× |
| Alpha 2 async, immediate | 475.74 | 576.51 | 1.20× |

Local cases run a million transitions. Alpha 1 uses 50,000 independent single-slot jobs. Neither group allocated during measurement on the measuring thread. Alpha 2 runs 192 sequential requests on each of 32 resources, retaining history and receiver receipts on both sides. For 6,144 jobs the handwritten batch allocated 1,995,520 B and alpha 2 allocated 2,002,944 B. The difference is 232 B per resource, matching the setup delta here. Recovery loses one reply and immediately retries. The handwritten paths specialize in the measured scenarios. Measurements exclude real network, disk and suspension delays.

A separate [search measurement](https://github.com/Immutive/Immutive/tree/spike/429-integrated-operations/docs/experiments/state-machines/evidence/search.txt) took about 434 µs and 390 KB per 111 traces. Exploration, Z3 and analyzers stay outside normal execution. Integrated cases missed the target of at most 1.10× handwritten time and no additional allocations. The alpha makes no API or storage compatibility promise.
