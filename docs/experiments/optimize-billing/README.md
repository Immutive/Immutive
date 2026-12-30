[日本語](README.ja.md)

# Recalculating an electricity bill after an edit

[Experiment #478](https://github.com/Immutive/Immutive/issues/478) computed an invoice from 4,096 meter readings. Changing the unit price reused the previous consumption total. Two successive row corrections triggered a scan.

In [Program.cs](Program.cs), `Rows` means `ImmutableList<Reading>` by default and `ValueList<Reading>` with ValueCollections. Each row is a `readonly record struct Reading(int Units)`. Ordinary LINQ and Optimize use the same expression.

```csharp
static long Total(Rows rows) => rows.Sum(row => (long)row.Units);
```

## Correctness

All 12 configurations checked each of 512 invoice amounts against a full array calculation in each of five rounds. The initial total was 40,960. Each round rejected 64 inputs and ended at 1,516,624 × 5.1 = 7,734,782.4. Separate explain-mode checks with Optimize alone and with all five products also matched `decimal.GetBits`. Both reported the same paths after the initial sum.

- **192 hits**. The 128 price changes (64 each via `with` and `WithPrice`) and 64 rejected inputs preserved the list reference. Reuse required no analysis of the price change method.
- **288 updates**. A single `SetItem` identified the source, result and position, so only one row's contribution changed.
- **32 scans**. With two edits, the last operation alone could not connect the current list to the previous total. The policy bypassed caching zero times. Every step still multiplied the total by the price.

## Cost per operation

The table summarizes round means from the [recorded run](billing.csv). Times show the median and range across five rounds. Allocation is the median on the executing thread. Each configuration started a fresh process per round and ran 64 warmup steps before measurement. The order reversed each round. Timings include input handling, updates, amount calculation and comparison. They exclude initial construction, the initial sum and UI rendering.

| Configuration | Median (µs) | Min–max (µs) | B/op |
|---|---:|---:|---:|
| Ordinary LINQ | 110.613 | 94.746–296.664 | 465.50 |
| Optimize alone | 8.042 | 6.093–12.640 | 398.00 |
| Handwritten | 0.432 | 0.399–6.683 | 393.50 |
| Immutability | 103.588 | 74.533–144.331 | 465.50 |
| Purity | 87.289 | 71.054–119.344 | 465.50 |
| Invariants | 75.508 | 73.816–122.811 | 480.50 |
| StructuralView | 103.256 | 78.021–122.782 | 1953.11 |
| ValueCollections | 103.991 | 74.638–138.178 | 493.00 |
| ValueCollections + Optimize | 7.718 | 4.536–12.527 | 425.50 |
| Five products | 106.581 | 90.512–106.990 | 1995.61 |
| Five products + Optimize | 15.699 | 7.166–58.095 | 1928.11 |
| Five products + handwritten | 4.323 | 2.546–21.713 | 1923.61 |

The median of paired Optimize time divided by ordinary time was 6.1% for the standard list, 7.9% for ValueCollections and 14.7% for all five products. Handwritten code knows both edited rows and can apply both deltas. With all five products, Optimize took 2.81 times as long as handwritten code. These are medians of within-round ratios, which can differ from ratios of the table medians. Optimize generated one file of 2,408 B on its own or 2,371 B with ValueCollections. The application DLL grew by 2,048 B in each case.

In [Input.cs](Input.cs), StructuralView starts a new draft for each meter input. Invariants or a handwritten check enforces the 0–9,999 range. Immutability checks the row type and Purity checks multiplication at build time. Optimize used the list type, edit relationship and safe integer projection. The experiment did not measure automatic use of the other four products' guarantees. Editing and validation still allocate. This short synthetic example varied substantially across rounds, so it cannot establish the relative performance of individual products or UI latency gains.

## Reproduce

Use Linux x64, .NET SDK 10.0.405, Python 3 and Release builds. Start in `products/Optimize` at the [package source revision](https://github.com/Immutive/Immutive/tree/fdaf59dde527e1edfa5fb2488c9f544e168bd67d37f11a3216338be8c8791f5b/products/Optimize).

```sh
dotnet pack src/Immutive.Optimize -c Release -o artifacts/feed
```

In this experiment branch with the [tested product revisions](https://github.com/Immutive/Immutive/tree/b8801fdad5cbcfb848454f551186fac9c62ecd90864b6202b657bdcd737bf7e7/products), switch to `docs/experiments/optimize-billing` and supply the local package path. Avoid concurrent builds or benchmarks.

```sh
export DOTNET_PROCESSOR_COUNT=2
python3 run.py /path/to/Immutive.Optimize.0.2.0-beta.1.nupkg --runs 5 > mine.csv
```

[run.py](run.py) disables tiered compilation at runtime and checks the restored package hash and Optimize file count. Set `NUGET_PACKAGES` to a fresh directory if a different build of the same version is cached. The measured package SHA-256 was `352970f50f27b59247eab83855075b896ac64c614a76762410897607f05bf8f1`.
