# Reproduce a save or recovery difference in the fewest steps

[日本語](README.ja.md) · [Research #340](https://github.com/Immutive/Immutive/issues/340)

Both versions asked for verification after a lost reply. On lookup one said “saved” and the other “retry”. Running the C# code found this two-step example automatically. We deliberately introduced a type-correct defect, bounded the search at four steps and sent no real orders.

## Try it

Use the .NET 10 SDK in this directory. No external packages are needed. Compare the synchronous version with `ForgetTicket`, an async variant that discards the store's lookup record on reply loss.

```sh
dotnet run -c Release --project Demo -- find ForgetTicket
```

```text
Difference depth=4 pairs=139
shortest difference: LoseAck Lookup
first one-sided input: CancelParked
```

After `LoseAck` both display a confirmed 8 at version 1 and a draft of 30. Both stores hold 30 at version 2. The first difference appears at `Lookup`. The command then replays the shortest word in fresh sessions, printing both values and request sequences. The checker reports `CancelParked` separately because it requires a suspended read.

Change the allowed actions, then try saving again on the correct delayed implementation.

```sh
dotnet run -c Release --project Demo -- find ForgetTicket CancelAck LoseAck Save Edit
dotnet run -c Release --project Demo -- find ForgetTicket CancelAck LoseAck Save Edit Lookup
dotnet run -c Release --project Demo -- replay Delayed CancelAck Save Lookup
```

1. Without lookup, `MatchWithinBound` means the specified actions reveal no difference within four steps.
2. Adding lookup exposes `LoseAck Lookup`.
3. Cancellation during acknowledgement requires verification. Saving again still requires verification and issues no requests. Lookup confirms the save. The sync path never waits. The async path waits seven times.

## What is compared

The [workflow](Demo/Workflow.cs) and [generator](Generator/DeriveAsync.cs) come unchanged from [#333](https://github.com/Immutive/Immutive/tree/4c31e9eed7a2ef4cab470c0c46280446fbb156be90edeb8163347ca51248c7be/docs/experiments/multi-await). `Inline` completes immediately and `Delayed` runs the same generated code with incomplete tasks. Acquisition, read, release, acquisition, write, acknowledgement and release can each suspend once and resume on the same thread. The [instrumented test store](Demo/Store.cs) is in memory. In the correct store, checking the version and applying a write are atomic and no work can still commit after release. Only one request can remain unconfirmed. A competing order releases stock and advances the version.

[Inputs and observations](Demo/Session.cs) count a save with its requested intervention as one step. Ties use the order below. Elapsed time and await count do not contribute to length.

| Input | Meaning |
|---|---|
| Save | Save the same order, including a retry while unconfirmed |
| CancelAck / LoseAck | Cancel or lose the reply after the write and before acknowledgement |
| CancelWrite | Cancel before a write reaches storage |
| RaceRead / RaceWrite | Compete just before reading stock or checking the write version |
| EditBeforeSend | Change quantity to 12 during acquisition of the write lease |
| Edit / Lookup / Refresh | Set draft to 12, look up the operation or accept a fresh baseline |
| CancelParked | Cancel while the read is suspended |

Each step compares reply, confirmed value and version, draft, verification flag, stored value and version, other orders' stock and the ordered events. Record acquisition and release after they happen, reads and writes after cancellation checks, lookup on entry to the store. Write and lookup include operation ID, draft revision, quantity and expected version. `Ack` marks the point just before returning the reply. Lookup and refresh use common synchronous code. Arbitrary I/O, exceptions, restarts and thread races are outside the experiment.

## Finding the shortest word

1. [Enumeration](Demo/Enumeration.cs) starts both versions from scratch for every candidate of length 1–4. A missing intervention ends the word. A one-sided intervention is classified separately, preserving the side and the path.
2. [Recording](Demo/Study.cs) shares execution only for equal remaining horizons and equal client and server states after resource release. The key includes the lookup ticket, sequence, draft revision and pending request. We specified this key and the observations by hand. Cumulative counters, times and buffers do not influence later decisions and are not restored.
3. Use [#334's Observation.cs](https://github.com/Immutive/Immutive/blob/1b0cd0d8c7ae0c93bf360d3e1a764f776954e3d6079c684b343a16d5ecb605d8/docs/experiments/observation/Observation.cs) [unchanged](Demo/Observation.cs). Refine the recorded table starting with equal remaining horizons. Separate states until availability, output and target group agree on every action within a group. Keep final outputs on edges and stop at the terminal.
4. [Comparison](Demo/Comparison.cs) walks pairs of states breadth first. Extend a prefix only when the action exists on both sides and its outputs match. Continue looking for differences even after finding a one-sided event. Each pair has the same possible continuations on every visit, so visiting it once suffices. The first distinct output gives a shortest word. Results distinguish a difference, a cutoff, a partial domain and a bounded match. The comparison budget counts visited pairs. Recording is separate.

## Checks

Run [the checks](Demo/Checks.cs) with `dotnet run -c Release --project Demo`. The [full output](evidence/checks.txt) includes step values and event order. Each comparison covers 11 inputs and 16,104 candidates. All 4,776 words available to both correct sync and delayed versions agreed. Another 507 words first reached an async-only action at the last step after matching prefixes. Excluding cancellation during a suspended read gives a bounded match. A one-pair limit returns `Incomplete` in the cutoff test.

| Injected defect | Shortest word | First visible difference | Caught by two manual cases |
|---|---|---|---|
| IgnoreCancel | CancelAck | Verify / Saved | Yes |
| IgnoreConflict | RaceWrite | Conflict / Stale, second store changed | Yes |
| ForgetTicket | LoseAck Lookup | Saved / Retry | No |
| UseDraft | CancelAck Edit Lookup | Both Saved, confirmed 30 / 12 | No |
| DoubleRead | Save | 1 / 2 reads | Yes |

In every comparison the recorded and minimized tables agreed with direct execution on each executed step, including availability, and on the shortest word. Correct sync states fell from 224 to 113 and delayed states from 250 to 113 including the terminal. Visited pairs fell from 223 to 112. Pruning by screen alone at the same depth missed `ForgetTicket`. Ignoring the event trace missed `DoubleRead`.

We [adapted](Demo/Refinement.cs) the [mapping from #336](https://github.com/Immutive/Immutive/blob/1b0cd0d8c7ae0c93bf360d3e1a764f776954e3d6079c684b343a16d5ecb605d8/docs/experiments/observation/Reuse.cs) to command sequences. Extending the 10 actions without lookup to all 11 on `ForgetTicket` raised the count from 100 to 146 states. Of the old classes reached with old actions, 14 have multiple possible new classes. Cancellation during acknowledgement and a lost reply now lead to distinct classes. New actions also reach new states, so the increase of 46 does not count ambiguous groups.

## Cost of checking

The [manual cases](Demo/Examples.cs) check two three-step sequences for cancellation and contention on both versions against independent expectations. Enumeration timings exclude the table audit. Record builds both tables, minimize reduces both, query compares already-built tables and build measures the entire process through comparison. Raw shares execution at identical states. Small also runs #334. Each row was measured independently. Medians need not add up.

| Method | Delayed µs | B | ForgetTicket µs | B |
|---|---:|---:|---:|---:|
| hand | 12.855 | 9,992 | 11.900 | 9,992 |
| enumerate | 141,743.423 | 86,163,552 | 140,596.451 | 86,107,600 |
| record | 12,605.324 | 8,951,680 | 10,623.629 | 9,587,144 |
| minimize | 6,215.153 | 581,464 | 7,240.421 | 633,624 |
| queryRaw | 369.988 | 32,976 | 392.505 | 33,080 |
| querySmall | 210.493 | 15,336 | 222.744 | 15,440 |
| buildRaw | 12,372.039 | 8,984,915 | 12,428.273 | 9,620,483 |
| buildSmall | 19,296.896 | 9,548,480 | 21,201.785 | 10,236,467 |

Raw was cheaper for a single comparison. Minimization made queries cheaper and construction more expensive. The two fixed cases alone cost least. These figures measure the checker. #333 measured the generated save operation.

Counting nonblank C# lines including comments gives 26 for the manual cases, 61 for enumeration and 132 for comparison plus 111 reused for minimization. Session adds 151 shared lines for operations, observations and snapshots. Study uses 30 lines to connect recording and replay. Store instrumentation, injected defects, checks and measurements are separate. The summary script reports each file.

## Reproduction and limits

Linux x64, Xeon Platinum 8573C, SDK 10.0.405, .NET 10.0.16. After warm-up the harness rotates case order. Numbers are medians per comparison across two processes with eight batches each. Allocations are measured on the executing thread. Shared host, illustrative timings. [Harness](Demo/Measure.cs) · [raw A](evidence/a.csv) · [B](evidence/b.csv) · [summary](summarize.py). Change CPU affinity if CPU 2 is unavailable.

```sh
export DOTNET_TieredCompilation=0
dotnet build Demo -c Release
assembly=Demo/bin/Release/net10.0/Demo.dll
dotnet "$assembly" > checks.txt
cmp checks.txt evidence/checks.txt
taskset -c 2 dotnet "$assembly" bench > a.csv
taskset -c 2 dotnet "$assembly" bench > b.csv
python3 -B summarize.py a.csv b.csv
```

The result applies to the fixed initial state and finite input set. A shared defect can escape differential checking. Unmatched interventions and steps beyond four carry no guarantee. [#345](https://github.com/Immutive/Immutive/issues/345) tracks the separate question of reproducing known differences with fewer regression tests.
