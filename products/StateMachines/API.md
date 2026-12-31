# Choosing an execution and recovery policy

[日本語](API.ja.md) · [Quick start](README.md) · [Applications](samples/Workflows/README.md)

If a device applied a command but lost the reply, keep its request ID. A new ID can repeat the effect. Choose the smallest contract that preserves the intended outcome.

| Need | API | What the application supplies |
| --- | --- | --- |
| Undo or redo edits | `History<T>` | Immutable values, maximum undo depth and when to adopt a proposal. |
| Edit immutable values | `Transition<S,I>.Step` | A pure decision returning `Accept(value)` or `Reject(reason)`, optionally a state predicate. Keep `result.State` even on rejection. |
| Plan commands | `Transition<S,E,C>.Step` | State, event and command types and a pure decision. The resulting `Commands` is an immutable array in issuance order. |
| Manage current state | `transition.Start()` → `StateMachine.Handle` | Share one instance. The caller runs the issued commands. |
| Run an effect | `Operation<S,I,E>.Bind` | Stable definition, one journal per logical resource and an `IReceiver<E>`. The initial journal value must be valid. The default policy stops after a lost reply. |
| Require progress under assumptions | `Analyze`, then `Bind(..., requireAutomaticCompletion: true)` | Evidence for the receiver contract and the clock, delay, recovery and scheduling bounds. A failed bind reports the missing condition. The host schedules retries. |
| Resume after process death | `OpenFile` or `OpenIndexed`, then `Pending`, `Resume` | Original definition, authority, start state, model types and storage. Keep ownership until all calls have finished. Dispose the journal or group. |
| Reduce writes or isolate delays | `IndependentGroup.Execute` or separate journals | Proof of independence, including shared limits, destinations and effects. A whole group shares one writer, even through `For(id).ExecuteAsync`. |
| Check input sequences | `Explore` | A finite input list, exploration limits and properties derived from requirements. |

## Defining transitions and owning state

Import `using static Immutive.StateMachines.Decision;` for the following calls. `Transition<S,E,C>` shares an initial value, a decision and an optional state constraint. Propose `Accept(next)`, `Accept(next, command)` or `Accept(next, first, second)`. Order and duplicates are preserved. Reject with `Reject(reason)`. Use `Transition<S,E>` and `Decision<S>` for a rule that never issues commands.

The [four workflows](samples/Operations/Business.cs) no longer repeat type arguments in each branch. Use `Accept(next)` to issue no command, even in a rule that can issue commands. A `Decision` is an unchecked proposal. A `StepResult` describes a checked computation. An `EventResult` also identifies the version observed by the machine when handling that event. Neither result confirms external execution.

In [bookings](samples/Constrained/README.md), Invariants controls value construction, the transition proposes changes and the model checks when acceptance and dispatch are required. For recovery, import `Immutive.StateMachines.Recovery` and call `transition.AsOperation("v1")` on the same definition. One package shares the transition and results. Import the `Verification`, `Recovery` or `Testing` namespace for model checking, recovery or replay tests respectively. Only indexed storage loads SQLite.

- `Step(state, input)` returns a `StepResult` for the supplied value. Each `Start()` creates an independent machine at the initial value and version zero. Other calls wait during decisions. Keep decisions short, free of I/O and waits. Recursive `Handle` on the same thread and machine throws.
- The `EventResult` from `Handle(input)` captures `State` and `Version` immediately after that event. `Current` reads both together at observation time. Rejection returns `Accepted == false` and a reason, preserving state and version. Decision exceptions and version overflow propagate before commit. Every acceptance advances the version, even for self-loops and empty command sequences.
- Enumerate a command-bearing result directly or read `result.Commands`. Rejection yields an empty sequence. Only the caller receives the result. Enumerating again returns the same values. For ordered execution serialize processing or forward every accepted version in order, including empty batches. Ordering across machines or processes, deduplication, delivery and external outcomes are outside this guarantee.
- For one recoverable operation give the definition to `Operation` and let the journal own the state. An acceptance with any command count other than one raises `InvalidOperationException` before recording or dispatch. Choose one owner. Calling `Handle` and then `Execute` on the same event evaluates the decision twice.

## Finite model checking

Import `Immutive.StateMachines.Verification` in your tests. The [report](samples/Verification/Program.cs) requires approval after the latest edit. Each edit invalidates approval, approval cannot be repeated until an edit, and publication is terminal. Approval applies synchronously to the current content. To handle a late reply about another revision, model revisions and replies too.

`var model = transition.Explore(inputs, maxStates: 100);` evaluates the actual `Step` breadth first from `Initial`. A rejection is one step back to the same state. Reuse the graph for multiple questions.

| Question | Method | Shortest input `Trace` |
| --- | --- | --- |
| Does a property hold in every reachable state? | `Always(state => ...)` | To a violating state |
| Are the decisions and results correct, including refusals and self-loops? | `EveryStep((before, input, result) => ...)` | Through the violating step |
| Is each issued command valid? | `EveryCommand((before, input, command) => ...)` | Through the violating issuance |
| Is there a path to a target? | `CanReach(state => ...)` | To the target on success |
| Is there a path to a target from each reachable state? | `CanReachFromEveryState(state => ...)` | To a state with no path to the target |

In [booking](samples/Verification/Booking.cs) the last question asks whether all seats can still be freed. It cannot guarantee that anyone will cancel. The initial state counts and a target can reach itself in zero steps. An empty trace also occurs when no path is reported. Always read `Verdict`. Input order breaks ties.

- **Assumptions**. Supply a fixed, nonempty list. Omitted inputs are outside the model. Use pure, deterministic, terminating functions and deeply immutable values with stable default equality and hashes. Equal states must agree on future behavior, observations and properties. Exceptions propagate.
- **History**. To detect facts the implementation forgot, supply `initialMemory` and `remember: (memory, input, result) => ...`. This updates even on refusals. The graph distinguishes pairs of `State` and `Memory` while each edge retains the original `StepResult`. The report independently records whether the last accepted event was approval. Retaining the entire history can make the graph infinite.
- **Results**. Exploration stops before exceeding either positive limit, `maxStates` including the initial state or `maxTransitions` (default 100,000). Read the retained `StateCount` and `TransitionCount`. If `IsComplete`, the checks cover arbitrary finite input sequences in this model. Otherwise a retained counterexample (`Violated`) or a reachability witness (`Satisfied`) is conclusive. Remaining questions return `Inconclusive`. Reachability from every state always requires complete exploration. Limit time and memory separately.
- **Responsibilities**. Constrain construction with Invariants if needed. Let `Step` decide transitions. A proposal rejected by `isValid` never becomes a reachable state. Independently check required acceptances to expose false refusals. `EveryCommand` holds vacuously when no commands are issued. Use `EveryStep` to check required counts and order. The graph explores serialized orders of concurrent inputs. External application order, loss and delays are covered only as modeled by states and events.

## Edit history

Use a small undo depth for interactive editing. Recording copies the retained entries into a private array. Time and allocation scale with the number of entries kept. Moves share the array and take constant time. Prefer immutable reference types for large snapshots. Keep a separate journal for long-term recovery.

- `new History<T>(initial, capacity)` shares immutable values without cloning or validating them. A history holds `Current` and at most `capacity` changes. Zero keeps only the current value. Negative capacities and null values are rejected. Older histories you hold keep their own entries alive.
- `Record(next)` records even equal values and drops redo in the new history. Skip it if an equal save should preserve redo. When using `Step`, record only if `Accepted`. Recording `result.State` on rejection would lose redo.
- Check `CanUndo` and `CanRedo` for availability. `Move(-1)` and `Move(1)` return a history one step back or forward. Unavailable moves and other arguments return null. Both moving and recording leave the original intact.
- `Revision` starts at zero and increases with each record or move. It detects stale reads even after returning to the same value. Forks and reloads can reuse numbers. Serialize publication in the application and check the store's version for conflicts. Reconcile lost replies with the store. Recovery across restarts requires separate persistence.

## What a result means

1. Read `runner.Current` for the current version and state. Submit a stable ID, that version and the input. `ExecuteAsync` and `ResumeAsync` use the same policy. Consume each returned `ValueTask` once. Local storage writes are synchronous.
2. `Rejected` keeps the source and creates no entry. Correct the input. `Busy` means another call or unresolved request occupies the owner. `Conflict` calls for inspecting the definition, endpoint, payload and expected version. A conflict can leave an already saved intent. `NotFound` on resume calls for checking the log. These last three statuses have no readable state.
3. `Completed` establishes a specific receipt. Old receipts can have older states. `Uncertain` keeps the local source until confirmation. A token already cancelled on entry prevents admission. Once execution starts, even cancellation before dispatch can leave a pending ID. Check the journal after cancellation or an exception. Never infer that a dispatch failed just because the call threw.
4. `NeedsReview` stops automatic dispatch. Freeze a pending operation early with `RequestReview`. Verify the exact receiver, key and effect using an independent trusted record. Supply a reference with `Resolve` only if application is confirmed and no harmful duplicate can follow, or non-application and a permanent block on late arrival are established. The latter returns `NotApplied`. Both resolutions consume the version. With insufficient evidence, leave the operation pending.

## Enforced conditions and external assumptions

The library checks the source and proposed state against the supplied predicate and serializes admission for one live owner. A decision must be pure and its values deeply immutable. Stable value equality must distinguish all business-relevant differences across serialization. A record containing a mutable array, an identity-based collection or a changing comparer can violate this contract. The grid uses immutable lists and content equality. It copies only the changed path and checks the whole plan. Persisted snapshots are complete values.

The receiver must account for at most one application per invocation, including transport retries. For keyed replay it must atomically retain the resource/request key with the application and confirm durable results only. The maximum delay includes pauses before dispatch. Clock rollback or a suspended process can invalidate a positive elapsed time. Use conservative bounds and a trustworthy elapsed clock across restarts or leave automatic replay disabled. `SameOutcome` requires harmless duplicates even after later writes. A device interlock is always external.

`ReplayExplorer` tests a selected input from `Transition.Initial` with an empty journal and ordered immediate deliveries. It reloads between attempts. The evidence excludes other starting states, input histories and unmodelled delays. A bounded search, an elapsed-time proof and actual receiver conformance answer different questions.

Both built-in stores limit individual JSON records to 16 MiB. Before admission they check that a resolution can repeat the key and include a reference of 1,024 UTF-8 bytes after JSON escaping. Use short stable references and keep evidence separately. This checks the record size. Disk space must still be available.

## Before upgrading

`1.0.0-rc.1` is a release candidate. It targets .NET 10 on Linux and Windows with one owner and at most one unresolved effect per resource. Indexed journals and groups require Linux and SQLite 3.37+ (`libsqlite3.so.0`).

- **From 0.1.0-rc.4** Add `using static Immutive.StateMachines.Decision;`. Replace `Decision<S,C>.Accept(next, cmd)` and `new(next, cmd)` with `Accept(next, cmd)`, and `Decision<S,C>.Reject(reason)` with `Reject(reason)`. For state alone, replace `Decision<S>.Accept(next)` with `Accept(next)`. Rename `command:` to `commands:`. Spell out types of nested constructors and use the intended literal type (for example `0L`) when inference needs help. To issue a derived command through a base type use `Accept<S,C>(next, cmd)`. Update recovery imports and aliases to `Immutive.StateMachines.Recovery`, including generated regressions, then rebuild clients.
- **From 0.1.0-rc.3 and earlier** Also rename pure `StateMachine<...>` definitions to `Transition<...>` and `operation.Machine` to `operation.Transition`. Read `Commands` on a proposed step and keep using `Effect` on journal entries. Use the named argument `commands` for `Accept` and `transition` for `Operation` and `ModelChecker.Explore`.
- **Public API.** Use the public types documented in the package XML. Branch on `Accepted` and `ExecutionStatus`. Error messages are for people. Pin the candidate version. A successful upgrade of one application does not establish source, binary or storage compatibility for others.
- **Stored data.** Both built-in stores check the resource, initial value and assembly-qualified identities of the state, input and effect types. Even an assembly version change can prevent reopening. Existing requests require the same definition, assumptions, guarantee and receiver contract. A mismatch can yield `Conflict` even after a successful open. Use the public journal API to read records. Editing JSON or SQLite directly can invalidate recovery.
- **Upgrade decision.** Pause intake, wait for active calls and close the owner. Isolate a complete copy from live receivers. Compare `Current`, `Pending` and historical receipts with the old application. Inspect `Pending` before calling `Resume`, which may send. If evidence differs, stop and reconcile. Never roll data back to undo an application update.

Proposed 1.x commitments include unchanged state and version on rejection, a version increment per acceptance, ordered commands with duplicates, exploration of the same transition with an explicit inconclusive outcome, and request identity and retry rules in recovery. Avoid depending on message text, tie breaking between shortest traces or internal file layout.

A stable release requires reviewed API and storage baselines, a documented migration path, and passing package, recovery and regression checks on each supported platform. Unresolved risks of lost or repeated effects block release.

### Comparing a pending plan before changing a rule

In the [upgrade test](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/Upgrade/Program.cs), request C adds 3 to 13 and sends 3. The proposed rule still reaches 16 but would send 6. On the isolated copy, let `saved` be the entry from `journal.Pending` when present and `candidate` the proposed `Transition<int, int, int>`. Compare the plan without dispatching anything.

```csharp
var proposal = candidate.Step(saved.Before, saved.Input);
bool matches = proposal.Accepted &&
    proposal.State == saved.After && proposal.Commands is [var effect] && effect == saved.Effect;
```

The comparison returns false for the doubled effect and for a rule that rejects 3. A match covers only this input and state. Also try the next input. Reusing a definition ID does not check that two implementations mean the same thing.

Keep the original plan. Under the original definition, reconcile C using independent evidence that the exact effect was applied and no harmful duplicate can follow. Leave C pending if evidence is incomplete. Use a new definition ID for changed semantics and new requests. The test reads C as 16 with the old definition after E has advanced `Current` to 25. Restoring the receipt does not make 16 the latest state.

## Operations and troubleshooting

| Symptom | Action |
| --- | --- |
| Timeout or abandoned waiter | Signal a cancellation token and observe the original task. An uncooperative receiver can keep the owner busy. Do not dispose a live owner or create a competing one. Isolate independently stoppable resources. |
| Write error, truncated frame or failed checksum | Stop dispatch. After a write error dispose and reopen the authoritative log. Preserve damaged files, recover the complete matching set and reconcile externally before proceeding. Never truncate, recreate or restore just one side to clear an error. |
| Old state or witness mismatch | Stop and verify freshness externally. A complete old file or a simultaneous rollback of both SQLite files can look valid. Retain an independently protected reference. |
| File is busy or SQLite fails to open | Check the other owner, stable private local paths, permission to lock files, free space and SQLite version. Linux requires working `flock`. Keep sidecars and rollback journals. Do not remove locks or use path aliases. |
| Model or rule change | Resolve open work with the old binary. Keep the exact package and model versions. Rehearse restoration, receipt checks and migration on an isolated copy. Use a new definition for changed meaning. Never discard accepted keys to reclaim space. |

Protect all files as plaintext. Monitor pending age, time left for safe retry, review backlog, disk growth, flush latency and restart time. A custom writer must atomically persist each entry before returning and provide fresh complete ordered reads. Neither network shares nor multi-owner storage are covered. Acknowledged physical durability requires storage and directory metadata that survive the intended failure mode.
