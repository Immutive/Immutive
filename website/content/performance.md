# Performance and memory

Decide whether you need one answer, a one-pass aggregate or a result people can reopen. A timer around `Compare` alone misses work performed as you read the result.

## Choose how much to evaluate {#evaluation}

| Question | Measure | What can still run |
|---|---|---|
| Did anything change? | [`HasChanges`](../api/structurecomparison/#member-haschanges) | Stops at the first change. Matching can already have read all the keys. |
| How many changes? | [`VisitChanges`](../api/structureschema-1/#member-visitchanges) | Sends events as it compares. Use `VisitValues` for a single input. |
| What changed, and where? | `diff.Changes.ToArray()` | Finishes enumeration, keeps details and allocates the array. Reuse `diff.Before` and `diff.After`. |
| What should another screen show? | [`ForDisplay` and rendering](../display/#tables) separately | Formatting and layout can cost more than detecting the change. |

[Run the Core examples](../core/#start) with the [two point lists](../concepts/#inputs). The visitor counts both coordinate changes. A list with A modified and B removed also gives **2**. Counting only `Modified` would miss the removal. Place the counter type inside the containing class and the call inside a method.

{{code:coreVisitor}}

{{code:coreCount}}

`complete` is `true` and `counter.Total` is **2**. Pass a struct by `ref` to receive its final state or pass a class directly. Return `false` in a callback to stop early. The visit then returns `false`. Events already received remain in effect, including when a later callback throws. To keep a [visit path](../api/structurevisitpath/) after a callback, use `ToPath()` inside it.

For a [value visitor](../api/istructurevaluevisitor/), `Enter` precedes children and `Leave` follows a completed group. `Value<T>` receives each scalar, including null. [Check early termination]({{github}}/tests/SelectionContracts/ArrayVisits.cs).

## Keep only results you need {#memory}

- Reuse the schema across immutable inputs. `Select` can skip unrequested calculations. Keys and predicate inputs may still be needed. [Share expensive intermediate calculations]({{github}}/benchmarks/price-sharing.md) explicitly when getters use the same data.
- Reuse the same [comparison](../comparison/#reuse) for a summary and its details. Values and failures can be reused. A new `Read` starts a separate evaluation. Identical references can skip getters entirely.
- Release the comparison, trees and displays when the review ends. With `Where` or `WhereDisplayValue`, keeping even one side can retain both inputs. [Check retention]({{github}}/tests/ChangeReuse/SnapshotSharing.cs).
- For large exports, use `WriteHtml` or a similar writer to avoid constructing the whole output string in your code. Intermediate display data and the writer's own buffers still consume memory.

## Read the numbers and reproduce the checks {#measure}

A [historical benchmark]({{github}}/benchmarks/Competitors/results/2026-12-17T233433Z-52884938f6e1/README.md) measured **103 changed prices across 1,024 keyed lines**, with distinct snapshots in the same order. The first two rows below both compute a count. The last keeps all changes.

| Generated schema, .NET 10.0.16 | Median per operation | Allocated per operation |
|---|---:|---:|
| `VisitChanges` counter | 63.61 μs | 13,640 B |
| `Changes.Count()` | 186.83 μs | 107,608 B |
| `Changes.ToArray()` | 189.12 μs | 108,456 B |

Measured on Linux x64, AMD EPYC 7763, two logical processors exposed to .NET, Release, tiered compilation disabled, commit `52884938f6e1` (0.4.0-alpha.1). These are warmed-up medians across four processes. Allocations cover the calling thread. Startup, retained memory, UI costs and the current build require separate measurements.

Run the [standard checks]({{github}}/benchmarks/README.md) from the repository root with the SDK in `global.json` and the .NET 10 runtime. They use a separate 512-line workload.

```sh
dotnet run --project benchmarks/StructuralView.Benchmarks -c Release -- --verify
```

Compare `median_us`, `B/op` and retained bytes (`live_B`) separately. Try `--display` for rendering or `--keys` for irregular and reversed IDs. Verify IDs, change kinds and counts before comparing speed. Repeat on your target runtime with no changes, the first or last item changed and a typical edit.

<!-- editing -->
For [Editing](../editing/), measure session creation, per-keystroke validation and rebuilding the model separately. A small number of visible rows does not bound the work of validation rules spanning the whole draft.
<!-- /editing -->
