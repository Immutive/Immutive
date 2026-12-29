# Immutive.StateMachines

[日本語](README.ja.md) · .NET 10 · 0.1.0-alpha.1 · local preview

Use ordinary C# to update an immutable value or keep it with a reason for declining the input.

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

Use the .NET 10 SDK. Run the following commands from the extracted ZIP. With a [source checkout](https://github.com/Immutive/Immutive/tree/spike/414-state-machines-alpha/docs/experiments/state-machines), first run `dotnet pack src/Immutive.StateMachines -c Release` to create the package in `packages`.

```sh
dotnet run --project samples/Counter -c Release
dotnet run --project samples/Operations -c Release
```

The first program prints the four lines above. The second exercises editing an order line, dispensing from a device, importing a batch and publishing a report. Each example checks the normal and lost-reply paths, rejection without dispatch and repeat submissions.

For an existing .NET 10 project, replace `/path/to/packages` with the absolute directory containing the nupkg. Keep the directory available as a NuGet source for future clean restores. The package has no external dependencies.

```sh
dotnet add package Immutive.StateMachines --version 0.1.0-alpha.1 --source /path/to/packages
```

## When the device stops responding

Write the decision to dispense 3 of 8 units once. A separate adapter handles dispatch. Here the device acts and the reply is lost. Run this as `Program.cs` with `Business.cs` and `MemoryAdapters.cs` from [samples/Operations](https://github.com/Immutive/Immutive/tree/spike/414-state-machines-alpha/docs/experiments/state-machines/samples/Operations) in the same project.

```csharp
using Immutive.StateMachines;
using Operations;

var station = new StateMachine<Device.Station, Device.Release, Device.Dispense>(
    new(8), Device.Decide, s => s.Stock >= 0);
var journal = new MemoryStore<Device.Station, Device.Release, Device.Dispense>();
var endpoint = new SimulatedEndpoint<Device.Dispense>(ReplaySafety.None, loseFirstReply: true);
DurableMachine<Device.Station, Device.Release, Device.Dispense> Open()
    => new(station, "station-1/v1", journal, endpoint);

var first = Open().Submit("release-17", station.Initial, new(3, GuardClosed: true));
Console.WriteLine($"{first.Status} stock={first.State.Stock} calls={endpoint.Calls}");
var recovered = Open().Resume("release-17");
Console.WriteLine($"{recovered.Status} stock={recovered.State.Stock} calls={endpoint.Calls}");
```

```text
Uncertain stock=8 calls=1
NeedsReview stock=8 calls=1
```

Actual stock at the device is unknown. The 8 is the local value at the start of this request. With `None`, recovery stops for review. Change the simulator to `Deduplicated` and the same ID is sent again. Two calls produce a single dispense, `Completed` and a stock of 5. The demo rebuilds the host in memory and uses a simulated device.

`StateMachine<S, I, E>.Step` proposes a target state and an external effect `E`. Read `Effect` only on acceptance. `DurableMachine<S, I, E>.Submit` records the plan and atomically advances `Prepared` to `Dispatching` before sending. Committing the new state requires both a `Confirmed` receipt and a successful write of `Completed`. For a saved request, `Resume` reads the latest entry, rechecks the invariant and uses the recorded effect without rerunning the decision.

| `ExecutionStatus` | Caller action |
| --- | --- |
| `Completed` | Apply this request's result only if it still matches the pending ID and resource version. |
| `Rejected` | Source and reason are available. No dispatch or new entry was made. |
| `Uncertain` | The request or just the reply may have been lost. Call `Resume` with the same ID. |
| `NeedsReview` | Automatic execution is terminal. Reconcile externally before allowing further work. |
| `Conflict` | Check the ID, original state, input, definition, guarantee, entry and concurrent writes. Dispatch may already have happened. |
| `NotFound` | No entry exists for the ID. Verify the ID and store. Resubmit the original request only after establishing that the interruption preceded insertion. |

`HasState` is false for `Conflict` and `NotFound`. Reading `State` then throws. `Uncertain` and `NeedsReview` expose the original source. If storage or dispatch throws, check the journal with the same ID before taking any further action.

### Conditions for recovery

- The host allows one unresolved request per resource across all processes. Track the ID, original state and input through restarts. Start new work only from a confirmed current version. After A goes from 8 to 5 and B from 5 to 2, `Resume("A")` returns 5. The host tracks the current value 2.
- IDs must be unique and never reused. Duplicating `Submit` requires the same original state and input. Choose types whose `EqualityComparer<T>.Default` captures domain equality. Change the definition ID when rules, encoding, target device or meaning change. Resolve earlier requests with their original definition.
- `ITransitionStore` is a trusted durable journal. Require current reads, insert-if-absent and atomic conditional stage changes. Acknowledge writes only after persistence. Throw on read failures. Retain entries through the retry horizon and change only the stage. These checks cannot detect arbitrary corruption or tampering.
- `IEffectHandler` must describe the endpoint's actual guarantee. `Deduplicated` requires durable atomic recording of the key and effect by the receiver. `Idempotent` requires every repeat to be harmless, including late arrivals and secondary effects. Guard against stale writes with versions where necessary. Use `None` when neither guarantee holds. Even a stop just before dispatch can then require review.
- A call makes at most one dispatch attempt. The API is synchronous with one external effect per accepted transition. Hardware interlocks, physical power-loss tolerance, atomic groups of effects, manual resolution and coordination of concurrent writers are outside the package.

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

Use the .NET 10 SDK and Python 3.10 or later. The commands check a source build, check the bundled package and collect new measurements, respectively. Each uses clean local restores in a temporary directory.

```sh
python3 -B verify.py
python3 -B verify.py --package packages/Immutive.StateMachines.0.1.0-alpha.1.nupkg
python3 -B verify.py --measure artifacts/measurements
```

Checks include the three programs from both guides, 54 state and input pairs, deliberate compile failures, 26 exception boundaries, three process exits after a simulated external write and six fresh launches. The tests do not cut physical power during a storage write.

[Recorded measurements](https://github.com/Immutive/Immutive/tree/spike/414-state-machines-alpha/docs/experiments/state-machines/evidence) on Linux x64, Xeon Platinum 8370C, SDK 10.0.405 and runtime 10.0.16. Release, one logical CPU, tiered compilation off. Five processes ran 16 measured pairs per case after four warm-up pairs each, alternating order. Times are medians in ns per operation. Ratios are medians of paired alpha / handwritten times. Maximum managed allocations on the measuring thread were 0 B per measured batch on both sides.

| Case | Handwritten | Alpha | Ratio |
| --- | ---: | ---: | ---: |
| Delegates, accepted | 2.75 | 13.10 | 4.79× |
| Delegates, mixed | 3.25 | 12.70 | 3.97× |
| Value rule, accepted | 2.82 | 3.16 | 1.07× |
| Value rule, mixed | 3.15 | 3.72 | 1.15× |
| Journal, normal | 85.83 | 105.77 | 1.26× |
| Journal, lost reply and recovery | 95.98 | 133.89 | 1.40× |

The local comparisons use one million integer transitions per batch with identical checks for source, input and target. Mixed includes cancellations and invalid targets. The journal comparisons use 50,000 independent requests, a shared in-memory port implementation and a handwritten path specialized for zero or one lost reply. Construction, ID generation, real storage and network latency are excluded. Each measurement checks the result. These timings describe this workload and runtime only.

This is an alpha for evaluation. API and persisted format compatibility may change.
