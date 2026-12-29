# How much recovery code can four workflows share?

[日本語](README.ja.md) · [Research #401](https://github.com/Immutive/Immutive/issues/401)

Four cases share one C# execution and recovery protocol when a request consists of a decision, one external effect and a local commit. A fixed business order reduced the check for five independent jobs from 32,768 reachable states to 36. If an outcome is unknown and retry lacks a safety guarantee, the host stops for review.

## A device that stopped responding

Run `dotnet run -c Release` here with the .NET 10 SDK to see [four examples](Examples/Demo.cs). Consider dispensing three items from a stock of eight. One [business function](Examples/Business.cs) determines whether to proceed and what state success would produce.

```csharp
public static class Device
{
    public readonly record struct Station(int Stock);
    public readonly record struct Release(int Units, bool GuardClosed);
    public readonly record struct Dispense(int Units);

    public static (Station Next, Dispense Effect, string? Error) Decide(Station state, Release input)
    {
        // The device still needs a physical interlock at the time of motion.
        if (!input.GuardClosed)
            return new(state, default, "open guard");
        if (input.Units <= 0 || input.Units > state.Stock)
            return new(state, default, "invalid quantity");

        var next = state with { Stock = state.Stock - input.Units };
        return new(next, new Dispense(input.Units), null);
    }
}
```

This is the complete `Program.cs` of a console referencing the spike assembly. The simulated device drops the reply after executing the operation. On an unknown result the caller resumes from the durable journal.

```csharp
using Supported;
using static Supported.Device;

foreach (var contract in new[] { Guarantee.Keyed, Guarantee.None })
{
    var port = new MemoryPort<Station, Release, Dispense>(
        Keyed: contract == Guarantee.Keyed, DropNextReply: true);

    var start = Work<Station, Release, Dispense>.RunNew(
        ref port, 42, new Station(8), new Release(3, true), Decide, contract);
    if (start.Error != null) throw new InvalidOperationException(start.Error);

    var outcome = start.Status == Phase.Uncertain
        ? Work<Station, Release, Dispense>.Resume(ref port, port.Saved)
        : start.Status;

    Console.WriteLine($"Device ({contract}) {start.Status} -> {outcome}, " +
        $"writes={port.Writes}, last confirmed={port.Saved.Current}");
}
```

```text
Device (Keyed) Uncertain -> Done, writes=1, last confirmed=Station { Stock = 5 }
Device (None) Uncertain -> Review, writes=1, last confirmed=Station { Stock = 8 }
```

A device that commits a receipt with its action can accept a retry under the same key and dispense once. Without that guarantee the host journal looks identical immediately before and after the effect. In `Review`, eight is the last confirmed stock. Actual stock is unknown to the host. Only the experiment observes `writes`.

## What to define and what to assume

| Case | C# decision and external request | Host or endpoint guarantee |
|---|---|---|
| Edit | Update a nested order line by grid row, check the parent budget with the reserve and sibling, then save the revision | Identical replacement can succeed again without overwriting someone else's change |
| Device | Check guard and stock, dispense units | A physical interlock at actuation and durable duplicate suppression |
| Import | Aggregate three readings at the required offset and append the delta | An application key prevents double addition |
| Report | Publish a paid-and-shipped count only if two summaries determine it | Same population and revision, safe replacement of the same output |

[Fixtures](Examples/Fixtures.cs) and [boundary checks](Checks/BusinessTests.cs) are test inputs. Domain rules live in `Decide`. [Core](Core) never branches on the business case. Initial business state is valid by assumption. A store that always rejects a stale revision needs a policy for recognizing an already installed identical result.

The report applies version checks from [#384](https://github.com/Immutive/Immutive/issues/384) and reasoning about two summaries from [#397](https://github.com/Immutive/Immutive/issues/397). If all four orders are paid and two shipped, the overlap is two. If three were paid, either one or two shipped orders could be paid. Source rows are required. Matching population size and revision alone cannot prove source identity. The provider must supply that guarantee.

## How power loss is checked

1. Persist the key, input, before and after values, effect and guarantee together at `Ready`. If acceptance was missed the caller resubmits the same input. Only an empty slot accepts a fresh insertion.
2. Save `Armed` before dispatch. After restart this entry leaves the outcome unknown. `Keyed` repeats the same key, `Overwrite` repeats the same replacement, `None` stops at `Review`.
3. Only durable external success permits saving `Done` and making the new local state current. Discard the live cursor on an exception and reload the latest record. Further lost replies may require further recovery.

[Lane](Core/Lane.cs) can pause after each step. [Work](Core/Work.cs) runs a fresh request or recovery in a single call. The host serializes admission and reserves a fresh slot before `RunNew`. Resubmission and recovery use the latest record. Concurrent stale copies, ID reuse, corrupted records and changing rules are outside the model.

[The checker](Checks/Graphs.cs) allows any finite number of power failures and lost replies for one valid input per case. Each journal save and each external operation is atomic. Their before and after states model interruption. Counts saturate at two. The checker also verifies that identical phase and count map to equal full data. After faults stop and the host resumes, successful completion and termination allowing manual review are checked separately from every reachable prefix. [Trace comparison](Checks/Equivalence.cs) checks ordered calls and payloads in both execution paths from each journal with and without reply loss.

[380 transitions](evidence/graph.csv) and [20 verdicts](evidence/verdicts.csv) matched an [independent Python checker](oracle.py). `safe` excludes false success and forbidden duplicates. `complete` requires Done after recovery. `quiescent` also permits Review. The `Blind` mutant trusts nonexistent deduplication. `Assumed` treats an unknown outcome as success. [Witnesses](evidence/witnesses.txt) explain why reaching Done alone is insufficient. The caller supplies the guarantee. Device capabilities cannot be inferred by inspecting the decision.

[The process test](disk_test.py) uses separate device and host files. A child exits before acceptance, after Ready, after Armed, after the effect or after Done. Ten exits with two guarantees and two fresh launches per exit produced eight single completions and two stops for review. Torn writes, real storage under a power cut and actual devices were outside the test.

## Supported states and state counts

[Admission](Core/Plan.cs) checks active jobs and ordering at runtime. The [two-station test](Checks/AdmissionTests.cs) verifies no writes on refusal and retention of the restriction after restart. These [reachable states](evidence/counts.csv) compose independent keyed jobs with disjoint destinations and one host-wide crash event.

| Jobs | Parallel | Serial in any order | Serial in fixed order |
|---:|---:|---:|---:|
| 1 | 8 | 8 | 8 |
| 2 | 64 | 28 | 15 |
| 3 | 512 | 80 | 22 |
| 4 | 4,096 | 208 | 29 |
| 5 | 32,768 | 512 | 36 |

Each job has an idle state, a finished state and six active states. Parallel admission costs `8^n` states. Serial admission still has `2^n + 6n·2^(n−1)` states due to completed subsets. Fixed order leaves a completed prefix and `7n + 1` states. We compared [enumeration](Checks/Products.cs) against independent formulas. These choices change which job can start, latency and throughput. Review may block subsequent jobs. Use only ordering that the application actually accepts.

After recovery each enabled step decreases the sum of remaining steps to Done, and an unfinished system always has an enabled step. A 1,000-state search budget makes the five-job parallel verdict inconclusive. A search cutoff cannot prohibit real operations. These are verification costs. Normal execution never constructs a graph.

## Execution time relative to handwritten code

Compare [straight-line code](Checks/Measurements.cs) with `Work` using the same business function, keyed memory port and three journal saves. The recovery workload includes losing the first reply, reloading and repeating. Each entry gives first run / separate rebuild. A ratio of 1.00 matches handwritten time.

| Case | Normal | Lost reply and recovery |
|---|---:|---:|
| Edit | 1.142 / 1.131 | 1.153 / 1.105 |
| Device | 1.031 / 1.080 | 1.146 / 1.134 |
| Import | 1.048 / 1.072 | 1.026 / 1.040 |
| Report | 1.079 / 1.028 | 1.000 / 1.019 |

The same five of eight conditions met the 1.10 threshold twice. Both edit paths and device recovery exceeded it. The stepwise `Lane` ranged from 1.40 to 1.84 times handwritten time. All three allocated zero additional bytes during measurement. Setup, delegate creation, graph search, physical I/O and process launch are excluded. Handwritten code targets the two measured paths only.

.NET SDK 10.0.405 on Linux x64, Release, tiering disabled, CPU 0. Port calls are non-inlined to preserve intermediate saves. Rotating order, 50,000 jobs per batch, three warmups, median of 15 paired ratios then median across five processes. [Initial results](evidence/costs.csv) · [Samples](evidence/samples.csv) · [Repeat](evidence/repeat/costs.csv) · [Repeat samples](evidence/repeat/samples.csv). Treat timings on a shared host as indicative.

## Reproduction

Run here with .NET 10 SDK and Python 3.12. The standalone ZIP omits product sources, so use `python3 -B verify.py --skip-purity` for the second command in that copy.

```sh
dotnet run -c Release
python3 -B verify.py
python3 -B measure.py ./local-measurements
```

[Purity](check_purity.py) from [#396](https://github.com/Immutive/Immutive/pull/396) and [#400](https://github.com/Immutive/Immutive/pull/400) accepted the four functions and detected all four injected clock reads with PURE001. Named value tuples fit the analyzer's supported subset. The initial custom generic result type exceeded it. The scope excludes arbitrary C# proofs and transactions spanning multiple external effects.
