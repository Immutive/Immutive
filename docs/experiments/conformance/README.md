# Generate history-sensitive tests from the correct save operation

[日本語](README.ja.md) · [Research #352](https://github.com/Immutive/Immutive/issues/352)

Generate tests of both immediate replies and later recovery without providing examples of defects. For orders up to four steps long, **761 cases and 3,015 steps** attained both lower bounds with fixed access sequences and identification requirements. If implementations can remember arbitrary history, the same assurance requires 4,116 cases and 16,464 steps.

## Try it

Use the .NET 10 SDK here. No external packages or live store are needed. Run the [frozen C# tests](Frozen/Tests.g.cs) against synchronous, immediately completing asynchronous and genuinely suspended asynchronous saves.

```sh
dotnet run -c Release --project Check
```

```text
PASS Sync cases=761 steps=3015
PASS Inline cases=761 steps=3015
PASS Delayed cases=761 steps=3015
```

For example, let another order release stock twice, then refresh. The store advanced from version 1 to 3. A client that merely increments its local version by one would pass an example with just one conflict. The suite caught this error in a version withheld from selection.

## What to write once

The [save workflow](Order/Workflow.cs) and [business rules](Order/Order.cs) are ordinary C#. The [generator from #333](Generator/DeriveAsync.cs) derives asynchronous saves. Only the correct sync path feeds test selection. The core of the [caller](Select/Program.cs) is below.

```csharp
var tree = new Traces<Input, Observed>(4, () => new Session(Lane.Sync).Execute);
var planner = new Planner<Input, Observed>(tree);
var words = planner.Local();
if (planner.Missing(words).Any()) throw new InvalidOperationException();
```

People still specify reset, finite inputs, intervention points and what counts as an observation in the [test adapter](Order/Session.cs). No scenarios, transition table or fault-specific expectations are required for selection. The adapter does not infer environmental contracts from arbitrary C#.

Start at confirmed 8, version 1, draft 30, stock 40, other orders 10. Execution is serialized, with at most one unconfirmed save, atomic version check and write, and no late commits after release. Each step checks reply, confirmed value and version, draft, verification flag, store values, requests including operation IDs, and acquisition and release order. An action and its scheduled intervention count as one step.

| [Trace code](Frozen/index.tsv) | Action |
|---|---|
| A | Save or retry |
| B / C | Cancel during acknowledgement after writing / lose the reply |
| D | Cancel before writing |
| E / F | Compete before read / before write |
| G / H | Edit during writer acquisition / edit normally. Set quantity to 12 |
| I / J | Look up operation / refresh |
| K | Cancel during a suspended read. Unavailable synchronously |

## Scope of the guarantee

Build the [trace tree](Select/Traces.cs) by replaying from reset. Of 16,104 candidates over 11 actions of length 1–4, 4,776 words are enabled in the correct sync version. Stop a branch if the requested event never occurs. Use [#334's refinement](Select/Observation.cs) to group equal-depth histories with identical available continuations and outputs through the remaining horizon. The class counts at depths 0–4 are **1, 7, 29, 75, 1**. Choose the first history in declaration order as the access sequence for each class.

The [planner](Select/Planner.cs) checks these requirements.

1. Test every enabled action a after every access sequence p. Assert all outputs along the path.
2. For the resulting word pa and each access sequence q for a different class at the same depth, test a shared continuation on both sides until the replies differ. Both sequences must be executable through the difference. Require this for every such pair.
3. Testing all intermediate outputs lets a longer test cover its prefixes.

**Conditional guarantee.** Assume deterministic execution and reset, and no more than the above numbers of distinguishable implementation states at the corresponding depths. Bound the possible responses to remaining inputs, including hidden memory, after histories admitted by the reference. Counting reference states alone does not establish this bound for a changed implementation.

Passing makes all representatives at a given depth distinct in the implementation. Access sequences are prefix-closed, so the second condition also covers pairs of representatives. The bound means those representatives exhaust the implementation states at that depth. The target of pa has been distinguished from every other representative, leaving only the class required by the reference. Induction from reset gives agreement on every reference-enabled word through the horizon. Missing a required input fails the test and is recorded separately from a different reply. New actions available only on the candidate are outside this guarantee.

## What is minimal

- Inspired by the [W method](https://doi.org/10.1109/TSE.1978.231496), uniform applies common identifying suffixes across each depth. This variant respects the horizon and partial inputs. Local allows a different continuation for each pair.
- Of 868 one-action extensions of access sequences, 757 are maximal under the prefix relation. No test can begin with two different maximal prefixes. Temporarily relax the obligation to test the other side of each distinction. Group possible continuations by the exact set of rivals they distinguish, following [#342](https://github.com/Immutive/Immutive/issues/342). As in [#348](https://github.com/Immutive/Immutive/issues/348), use bounds to stop early. The [set cover search](Select/Cover.cs) prunes branches unable to improve a known cost.
- The sum of independent local optima is a lower bound. A [second calculation](Select/Proof.cs) reconstructs classes from raw outputs and enumerates unions of coverage sets, minimizing steps and cases separately. The lower bounds are 3,015 steps and 761 cases. The suite reaches both and passes all obligations including the matching sides. We have no global minimum proof across different access choices or identification criteria. Generation stops if required checks fail on a different input.
- In a [two-command example](Select/Tiny.cs) of depth three with layer bounds 1, 2, 2, 1, an [independent audit](Check/TinyAudit.cs) covers all 65,536 Boolean-output tables. All except the four equivalent tables are detected. Of 16,384 subsets of 14 words, 576 were complete. Even without access or identification constraints, the minimum fixed reset-based suite has six cases and 18 steps, matching the generator.
- **Without a state bound** an implementation could change only the final reply on any untested maximal word. Every maximal word is necessary. Checking intermediate outputs makes them sufficient. All maximal words here have four steps, requiring exactly 4,116 cases and 16,464 steps.

## Post-freeze detection and cost

After the [commit freezing inputs, selection and expectations](https://github.com/Immutive/Immutive/tree/224643a9b614560c477c134a4d68c54e210cd6e61f35f14ac584c6ce5ffe3cb8/docs/experiments/conformance), a separate reviewer who saw only the correct Order sources chose six defects without seeing the tests. We [applied them one at a time in an isolated copy](mutations.py) and separately tried six previous defects. There was no reselection.

| Method | Cases | Steps | New /6 | Prior /6 | Median µs | Allocated B |
|---|---:|---:|---:|---:|---:|
| manual | 2 | 6 | 2 | 4 | 10.603 | 5,584 |
| known | 2 | 5 | 1 | 5 | 10.711 | 5,296 |
| access | 78 | 232 | 5 | 3 | 490.230 | 227,304 |
| edge | 757 | 2,810 | 5 | 5 | 4,951.823 | 2,429,624 |
| uniform | 936 | 3,708 | 5 | 6 | 6,157.706 | 3,054,512 |
| **local** | **761** | **3,015** | **5** | **6** | **5,277.362** | **2,577,712** |
| all | 4,116 | 16,464 | 5 | 6 | 25,991.626 | 13,033,904 |

Manual and known are the two manual scenarios and the suite selected for five prior defects from [#345](https://github.com/Immutive/Immutive/tree/575f955d14bc016caa7e55d128213249b312b851bca18636a66b61617a12e4b4/docs/experiments/regression), [adapted to the common runner](Check/Plans.cs). Access reaches the representatives. Edge adds every enabled next action. All checks all enabled histories including prefixes. Edge missed the prior fault that forgets the lookup ticket on reply loss. Local caught it with cancellation before write → lost reply → lookup (DCI).

The [detection log](evidence/evaluation.txt) gives a shortest prefix to a difference within each suite. Each case stops at its first discrepancy. Evaluation proceeds with the next case. Five holdouts involved same-value re-edit, skipped versions after contention, mixing version and revision, rejecting the exact stock limit, and returning a precommit version. The stock limit prevented the requested interventions in manual and known. These unavailable inputs were not counted as detections.

### Three limits demonstrated

1. The remaining holdout ignores cancellation during K and issues an extra read. Every suite derived from sync missed it. An async-only check caught the different requests despite identical replies. See [#356](https://github.com/Immutive/Immutive/issues/356).
2. In a separate control, remember consecutive refreshes and change only the fourth reply. Sync class counts rose to 1, 8, 30, 76, 1. The reduced suites passed. Only all exposed JJJJ. See [#355](https://github.com/Immutive/Immutive/issues/355).
3. If both versions incorrectly reject the exact available stock, comparing them alone cannot reveal it. An [independent expectation](Check/Evaluation.cs) checks that saving 40 − 10 = 30 succeeds. The reference needs its own validation.

## Reproduce

```sh
dotnet run -c Release --project Select -- /tmp/immutive-352-new
diff -r Frozen /tmp/immutive-352-new
```

Use a fresh output directory. Under the frozen conditions the diff is empty. Following [#315](https://github.com/Immutive/Immutive/issues/315), verification checks the [listed file contents](freeze.sha256) as well as regenerated artifacts. Matching signatures alone would not catch a change of behavior.

```sh
python3 -B verify.py
python3 -B verify.py --measure --cpu 2 --output /tmp/immutive-352-measure
python3 -B summarize.py
python3 -B summarize.py evidence/repeat
```

Linux x64, Xeon Platinum 8573C, SDK 10.0.405, .NET 10.0.16, Release, tiering disabled. Choose an available CPU and fresh output directory. The [harness](Check/Measure.cs) rotates order over seven batches per process with three processes after warm-up. Timings cover a whole suite on the healthy delayed path and allocations on its executing thread. Build, initialization and failure diagnostics are excluded. Planning all strategies and rendering code including first use took [353 ms](evidence/selection.txt), excluding the audit. Detection results agreed across the [first run](evidence) and [clean repeat](evidence/repeat). Network and cross-thread contention costs were not measured.
