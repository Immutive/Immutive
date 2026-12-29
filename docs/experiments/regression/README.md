# Recheck known save defects in the fewest steps

[日本語](README.ja.md) · [Research #345](https://github.com/Immutive/Immutive/issues/345)

Generated C# detects all five known defects in **two cases and five steps**. This is minimal over the candidates we tried, each bounded to four steps. A handwritten test of the same steps compiled to the same Release instructions. Unknown defects can still escape.

## Try it

Use the .NET 10 SDK in this directory. No external packages or live store are required. Run the same [generated tests](Demo/Regression.g.cs) on the repaired delayed version and on one that incorrectly confirms the current draft during lookup.

```sh
dotnet run -c Release --project Demo -- test Delayed
dotnet run -c Release --project Demo -- test UseDraft
```

The first command prints `PASS Delayed`. The second exits with code 1 at `case 2, step 3 (Lookup)`. The [diagnostic](evidence/failure.txt) shows that both report success, a draft of 12 and a stored quantity of 30. Only the displayed confirmed quantity differs, expected 30 and actual 12. An unavailable intervention would return code 2.

Use a fresh file name to generate a new suite separately.

```sh
dotnet run -c Release --project Discover -- emit /tmp/OrderTests.cs
diff -u Demo/Regression.g.cs /tmp/OrderTests.cs
```

Unchanged inputs give an empty diff. Review changes to expectations against independent business examples. Learning the answer again on every test run can turn a regression into the new expected behavior.

## Why five steps

Start every case with the same order as [#340](https://github.com/Immutive/Immutive/tree/664daa0a22c981c7e71875fdb7e9af4a3792058e64a378fa01e94bf00fd1e693/docs/experiments/replay), confirmed quantity 8 at version 1 and draft 30. Sessions are independent, the UI is serialized and at most one request can remain unconfirmed. The store checks the version and writes atomically. Nothing can commit after release. A save and its scheduled intervention count as one step. Compare each reply, confirmed value and version, draft, verification flag, stored data, requests including operation IDs and the order of resource releases.

| Known defects | Case 1 | Case 2 |
|---:|---|---|
| 5 | RaceWrite | LoseAck → Edit → Lookup → CancelAck |
| 6 | LoseAck → Edit → Lookup → RaceWrite | CancelAck → Save |

For the initial five defects, a race just before writing exposes both a skipped version check and a duplicate read. In a separate case, lose a reply after writing, edit the draft to 12 and look up the operation. This reveals a forgotten ticket or confirmation of the wrong draft. Finally save 12 and cancel after the write during acknowledgement to expose ignored cancellation.

| Selection | Cases | Steps | Detected |
|---|---:|---:|---:|
| [Original manual examples](Demo/Examples.cs) | 2 | 6 | 3/5 |
| First shortest counterexample per defect | 5 | 8 | 5/5 |
| Best subset of those five | 3 | 6 | 5/5 |
| Automatically selected from all candidates | 2 | 5 | 5/5 |
| [Independently chosen by hand](Demo/Hand.cs) | 2 | 5 | 5/5 |

**Using just the five original witnesses takes at least six steps.** Reaching five required executable faulty and repaired versions to discover overlap with other sequences. Minimize total steps, breaking ties by case count. The objective excludes elapsed time and sharing setup between cases.

## Selection and cross-checks

1. [Corpus](Discover/Corpus.cs) uses [#334's tables](Discover/Observation.cs) and [#340's comparison](Discover/Comparison.cs). Eleven inputs yield 16,104 candidates of length 1–4. Keep the 4,776 supported by both correct versions. Track the 507 matching prefixes that end in a one-sided input separately. For each faulty version only count the first observed difference on mutually available inputs.
2. Apply [#342](https://github.com/Immutive/Immutive/issues/342)'s classification by combinations of predicate results. Keep a shortest representative of each exact set of detected defects. With independent cases and positive costs, a duplicate or longer representative cannot improve the score. [Cover](Discover/Cover.cs) retains the best cost and case count for each covered set, comparing inclusion and exclusion of each representative. At most K × 2^F state checks for K representatives and F faults. The spike limits F to 16 and reports missing coverage.
3. [Independent enumeration](Discover/Exhaustive.cs) runs every candidate from scratch without tables, checking availability and coverage. All 4,096 subsets of the 12 nonempty classes confirm the same optimum. Another 256 small problems were checked against exhaustive subsets before grouping. [Selection results](evidence/selection.txt)
4. [Emit](Discover/Emit.cs) checks each fault again in the actual test order. If an unavailable intervention prevents detection, emission stops. The generator freezes observations agreed on by the repaired sync and async versions as C# literals. [Replay](Demo/Assert.cs) uses ordinary calls and assertions with no search or reference implementation running alongside.

### Counts alone are insufficient

We used [#343's Basis](https://github.com/Immutive/Immutive/blob/2db6f521b459916765ae22a263dda1b59528a31273212c6df392b0c42985e3b0/docs/experiments/observation-compiler/Playground/Basis.cs) [unchanged](Discover/Basis.cs) to derive [a counterexample](Discover/Overlap.cs). Two pools of three four-step candidates have identical detection counts of 1, 1, 1, 1 and 3. In one pool a single test covers cancellation and contention, so two tests and eight steps suffice. The other needs all three tests and twelve steps.

## What escaped and what changed

- The initial suite missed a sixth fault that starts another save while the previous result remains unconfirmed. The original manual examples caught it. Saving again after cancellation causes an extra read and a version conflict. No duplicate write occurs. Adding this fault and reselecting gave [two cases and six steps](Demo/Extended.g.cs) detecting all six. We checked all 2,097,152 subsets of 21 classes.
- Omitting events hides duplicate reads. Omitting lookup hides both lost tickets and wrong draft confirmation. Recompute groups and expectations after changing inputs or observations. Injecting the same confirmation fault in both versions defeats differential checking. Independent expectations and the previously frozen suite both caught it. [Replay results](evidence/replay.txt)
- For the additional fault we supplied an [implementation](Demo/Order.cs) and [execution mode](Demo/Session.cs) and added one entry to the target list. The selection and emission algorithms stayed the same. Five steps took 18 nonblank lines by hand and 24 generated lines. Reselecting six steps produced 27 lines with no manual rewrites of the assertions. The generator and observation adapter are separate. The summary reports file sizes.

## Execution cost

Each measurement covers one five-step suite. Run both tests against the same version. Times are medians per method. Ratios are medians of paired generated / handwritten times. Allocation medians matched.

| Mode | Hand µs | Generated µs | Ratio | Repeat ratio | B each |
|---|---:|---:|---:|---:|---:|
| Sync | 5.295 | 5.297 | 0.994 | 1.019 | 4,120 |
| Inline | 6.732 | 6.564 | 0.987 | 1.011 | 4,120 |
| Delayed | 9.507 | 9.492 | 0.998 | 0.974 | 5,296 |

Both runs met the predeclared target of at most 1.10 with no extra allocation. Release Run methods had byte-identical 225 B IL and identical [diffable JIT listings](evidence/jit.txt) after removing method names (2,790 B of code each). Some batches with a generation 0 GC showed about 0.189 B more per suite. Reversing method order kept the increases at the same batch positions. Allocation distributions matched. Measurements include sessions and trace strings. On this shared host individual ratios varied from 0.247 to 2.231.

[Derivation](Discover/Cost.cs) took a median 106.1 ms and 38,427,696 B, with 108.2 ms on repeat. Selection alone on recorded candidates took 40.9 µs. Rechecking and emitting a selected suite took 68.5 µs. Derivation includes table construction, grouping, selection and source generation. Replay is separate. Timings exclude build, file I/O, independent exhaustive verification and failure diagnostics.

## Reproduction and scope

```sh
python3 -B verify.py
python3 -B verify.py --measure --cpu 2 --output /tmp/immutive-345
python3 -B summarize.py
python3 -B summarize.py evidence/repeat
```

Linux x64, Xeon Platinum 8573C, .NET SDK 10.0.405, .NET 10.0.16, Release, tiering disabled. Choose an available CPU and a fresh output directory. After warm-up, use 4,096 invocations per batch and alternate within 12 pairs per process. Three processes per starting order give 72 pairs per mode. Derivation uses three processes and six batches each. [Initial data](evidence) · [clean archive repeat](evidence/repeat) · [verification](verify.py)

Results are limited to this in-memory store, initial state, interventions, separately reproduced faults and observations. Live transport, arbitrary concurrent writes and histories beyond four steps per case are outside the study. [#352](https://github.com/Immutive/Immutive/issues/352) asks how correct behavior alone can guide tests for unknown faults.
