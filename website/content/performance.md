# Performance and memory

Decide whether you need one answer, a one-pass aggregate or a result people can reopen. A timer around `Compare` alone misses work performed as you read the result.

## Choose how much to evaluate {#evaluation}

| Goal | Measure | Stopping point |
|---|---|---|
| Detect a change | [`diff.HasChanges`](../api/structurecomparison/#member-haschanges) | First difference or end. Matching may have read all keys. |
| Count once | [`schema.VisitChanges`](../api/structureschema-1/#member-visitchanges) | End for a full count. Returning `false` from a callback stops the visit and makes it return `false`. |
| Reopen details | `diff.Changes` | As far as you enumerate. `ToArray()` consumes all changes and allocates an array. |
| Show another view | [`ForDisplay` and rendering](../display/#tables) | Measure each separately. Formatting and layout can cost more than change detection. |

[Run the counter](../core/#start) on the [two point lists](../concepts/#inputs). Call this inside a method.

{{code:coreCount}}

**`counter.Total` is 2** and `complete` is `true`. If A changes and B disappears, the total is still 2. Count both `Modified` and `Structural` callbacks to include the removal.

<details><summary>Counter definition to put inside the containing class</summary>
{{code:coreVisitor}}
</details>

Pass a struct by `ref` or a class directly. Stopping or throwing never undoes earlier callbacks. Call [`path.ToPath()`](../api/structurevisitpath/) inside a callback to retain the path.

For one input, use [`VisitValues`](../api/istructurevaluevisitor/). `Enter` precedes children, `Leave` follows a completed group and `Value<T>` receives each scalar, including null. [Early termination tests]({{github}}/tests/SelectionContracts/ArrayVisits.cs).

## Share definitions or evaluated results? {#memory}

| Reuse | What it saves |
|---|---|
| Same schema across inputs | Field definitions and rules. Each `Read` or `Compare` starts a new evaluation. |
| Same [comparison](../comparison/#reuse) for summary and detail | Already evaluated values, failures and changes. Keep `diff.Before` and `diff.After` for this comparison. |
| One baseline for multiple comparisons | Use `CompareTrees` on standalone reads from the same schema instance. |

`Select` can skip unrequested calculations. Keys and predicates may still need values. Identical references can bypass reads. [Share expensive intermediate calculations]({{github}}/benchmarks/price-sharing.md) explicitly.

Release comparisons, trees and displays after use. With `Where` or `WhereDisplayValue`, [keeping one side can retain both inputs]({{github}}/tests/ChangeReuse/SnapshotSharing.cs). For large exports, `WriteHtml` avoids a single output string. Display data and writer buffers still use memory.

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
