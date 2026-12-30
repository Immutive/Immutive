# Cost per operation and per restored resource

[日本語](README.ja.md) · [Immutive.StateMachines](../README.md) · #432

Use Python 3 and the .NET 10 SDK from the extracted ZIP root. In a source checkout run `dotnet pack src/Immutive.StateMachines -c Release` first.

```sh
python3 -B study/measure.py
```

To compare two local packages, provide the earlier package separately.

```sh
python3 -B study/measure.py \
  --baseline /path/to/Immutive.StateMachines.0.1.0-alpha.2.nupkg \
  --candidate packages/Immutive.StateMachines.0.1.0-alpha.4.nupkg \
  --output artifacts/study
```

The driver builds the same [C# consumer](Program.cs) for each version in a fresh temporary directory with a local feed and empty package cache. It verifies that the DLL matches the supplied package byte for byte.

## Comparing with a smaller handwritten index

```sh
python3 -B study/measure.py --compact-hand --output artifacts/study-compact
```

This option changes only the handwritten control at compile time. With the rule, receiver and policy fixed, each completed ID needs just the source version, input and resulting value. The control keeps a full plan for the pending request and preallocates the index for half the record count when reopening a known history. Admission, validation, writes and suspension follow the same path. This gives a practical estimate of the low end of the cost for this specific counter. Keep the output separate because both modes use the same CSV columns.

## Reading summary.csv

| Case | Work included | Unit |
| --- | --- | --- |
| `new` | Create an operation definition, bind a resource and run 1 or 64 increments | Per increment |
| `shared` | Reuse the definition and bind each resource as above | Per increment |
| `suspended` | Use the shared definition and suspend on every receiver call | Per increment |
| `rebuild` | Reopen and bind a journal with 0, 1, 64 or 1,024 confirmed IDs, two records each | Per resource |

Each increment batch has 4,096 calls with prebuilt IDs. The receiver counts dispatches. It returns an incomplete `ValueTask` in the async case. The caller checks suspension, then signals completion on the same thread. This measures the cost of suspending and resuming without scheduler delays. The runs exclude real receiver deduplication, network and disk. Rebuild starts with the records already in memory.

The handwritten control specializes the same successful path for a fixed counter. Both sides check admission, version and state, publish the pending and confirmed values and index requests by ID. Before timing, probes check rejection, conflict, overlapping requests, duplicates, receiver failure, call counts and write order. By default the control stores the full public `JournalEntry` for each ID, so its sizes can also change across versions. It only reopens confirmed histories and does not implement general recovery.

Each package runs in four Release processes, alternating package order, with tiered compilation disabled and one CPU where supported. Each case gets three warmup pairs and ten measured pairs per process, alternating which side goes first. Time in ns and current-thread allocations in bytes are medians. `paired_ratio` is the median of the 40 API / hand time ratios. Timing varies with host load.

For rebuild, `live_B` estimates additional managed memory after collection using `GC.GetTotalMemory(true)` with several restored resources held at once. The summary takes the median of four probes. Already loaded records and shared keys are excluded. In `samples.csv`, only the `retained` rows put live estimates in `hand_B` and `api_B`, with zero time.
