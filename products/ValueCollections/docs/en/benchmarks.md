# Benchmarks and competitive comparison

[日本語](../ja/benchmarks.md) · [Complexity](complexity.md) · [Historical 142 cases (CSV)](../benchmark-results-49669180104.csv)

[Comparison CSV](../benchmark-results-e38b863-competitive.csv) · [e38b863](https://github.com/Immutive/Immutive/tree/e38b863c2ff78280edb66b90a5a55ac00eea81168f1015e89644a7e21ae07fcf/products/ValueCollections)

## Measurement conditions

Measured on 2026-12-30 on shared Linux x64, Intel Xeon Platinum 8573C, SDK 10.0.405, .NET 10.0.16 and BenchmarkDotNet 0.15.8. Sequences use the integers 0 through 4,095 in ascending order. Sets and dictionaries use the same 4,096 integer keys shuffled with seed 42. Lookup times are per operation over batches of 64, with 50% hits for sets and dictionaries. Batch includes 16 edits and the final snapshot. Equality compares distinct values with equal contents. Competitors include the BCL, Badeend.ValueCollections 0.3.2, ImTools.dll 4.0.0 and TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74.

We ran the comparisons concurrently in separate checkouts, pinning dictionaries to CPU 1, sets to CPU 2 and sequences to CPU 3. Other work ran on CPUs 0 and 4. Each case used one launch, three warmups and three measurements. The CSV contains the 114 tabulated cases and 11 variants with different implementations or output contracts. In 100 of 125 cases, the 99.9% confidence interval half-width exceeded the mean. These short runs on a shared host do not establish a speed ranking.

The two ValueCollections sets in the tables are `ValueSet` and `ValueHashSet`. They do not measure the changes to `SetEquals` or `Add` on sorted sets. [Set operation costs](complexity.md#sets) · [Previous comparison](../benchmark-results-27fd8eb-competitive.csv) · [Previous retention samples](../benchmark-retained-27fd8eb.json)

The initial builds of the BenchmarkDotNet projects for dictionaries, sets and the pipeline smoke test timed out. We increased the build timeout from 120 to 600 seconds and kept the measurement settings unchanged. To reproduce these runs, use three separate checkouts of the same commit and run the following blocks concurrently, each from its own product directory.

```sh
export DOTNET_PROCESSOR_COUNT=1 NuGetAudit=false UseSharedCompilation=false
taskset -c 1 dotnet build benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release
taskset -c 1 dotnet benchmarks/Immutive.ValueCollections.BenchmarkDotNet/bin/Release/net10.0/Immutive.ValueCollections.BenchmarkDotNet.dll --filter '*CompetitiveDictionaryBenchmarks*' '*CompetitiveDictionaryEqualityBenchmarks*' --artifacts "$PWD/artifacts/benchmarks/measurement/competitive-dictionary" --exporters json --job short --buildTimeout 600
```

```sh
export DOTNET_PROCESSOR_COUNT=1 NuGetAudit=false UseSharedCompilation=false
taskset -c 2 python3 -B benchmarks/run.py retained --profile competitive-dictionary
taskset -c 2 dotnet build benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release
taskset -c 2 dotnet benchmarks/Immutive.ValueCollections.BenchmarkDotNet/bin/Release/net10.0/Immutive.ValueCollections.BenchmarkDotNet.dll --filter '*CompetitiveSetBenchmarks*' --artifacts "$PWD/artifacts/benchmarks/measurement/competitive-set" --exporters json --job short --buildTimeout 600
```

```sh
export DOTNET_PROCESSOR_COUNT=1 NuGetAudit=false UseSharedCompilation=false
taskset -c 3 python3 -B benchmarks/run.py smoke
taskset -c 3 dotnet build benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release
taskset -c 3 dotnet benchmarks/Immutive.ValueCollections.BenchmarkDotNet/bin/Release/net10.0/Immutive.ValueCollections.BenchmarkDotNet.dll --filter '*CompetitiveSequenceBenchmarks*' --artifacts "$PWD/artifacts/benchmarks/measurement/competitive-sequence" --exporters json --job short --buildTimeout 600
```

The smoke test is separate from the timing results. If its Dry build times out, rerun just that step from the same product directory. We ran this retry on CPU 4.

```sh
taskset -c 4 dotnet benchmarks/Immutive.ValueCollections.BenchmarkDotNet/bin/Release/net10.0/Immutive.ValueCollections.BenchmarkDotNet.dll --filter '*PipelineSmokeBenchmarks*' --job Dry --artifacts "$PWD/artifacts/benchmarks/dry" --exporters json --buildTimeout 600
```

## Choosing storage

Consider persistent storage for frequent edits and retained histories, hash/frozen storage for read-heavy workloads, and arrays for contiguous sequences. See the array equality and competitive profiles for the measured costs under their respective workloads. Competitors win some operations; no universal superiority is claimed. Reusable Build differs from terminal competitor Build. External UnsafeMoveFrom requires exclusive ownership.

## Competitive comparison by operation (114 cases)

For each operation, normalize separately to the two ValueCollections storage implementations (1.00). Ratios are candidate / reference; lower is better. Each ratio cell is time ratio / allocation ratio. A zero allocation denominator is shown as —; compare measured B/op instead. Time is ns/op, and Error is the 99.9% confidence interval half-width. Bold rows identify references. Do not compare ratios across operations or CPUs. Dictionary batch compares reusable Badeend output; sequence and set batch use the benchmark’s terminal Badeend output, not an identical builder lifecycle.

<!-- competitive:start -->

### Sequences

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 64187.77 | 1022480.12 | 16440 | 2.84 / 0.50 | 6.78 / 13.01 |
| BCL ImmutableList | 12327.90 | 49128.03 | 1176 | 0.55 / 0.04 | 1.30 / 0.93 |
| **ValueArray** | 22567.46 | 209193.57 | 32928 | 1.00 / 1.00 | 2.38 / 26.05 |
| **ValueList** | 9470.16 | 46260.09 | 1264 | 0.42 / 0.04 | 1.00 / 1.00 |
| Badeend | 15076.96 | 68584.02 | 16456 | 0.67 / 0.50 | 1.59 / 13.02 |
| Trees | 38819.97 | 80281.70 | 560 | 1.72 / 0.02 | 4.10 / 0.44 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 10593.39 | 46000.61 | 16408 | 0.80 / 1.00 | 0.03 / 0.08 |
| BCL ImmutableList | 370525.03 | 1242021.60 | 196632 | 27.94 / 11.95 | 1.19 / 1.00 |
| **ValueArray** | 13262.65 | 105244.68 | 16448 | 1.00 / 1.00 | 0.04 / 0.08 |
| **ValueList** | 310277.75 | 1533952.34 | 196672 | 23.39 / 11.96 | 1.00 / 1.00 |
| Badeend | 8672.23 | 39702.01 | 16456 | 0.65 / 1.00 | 0.03 / 0.08 |
| Trees | 489208.23 | 705733.00 | 45776 | 36.89 / 2.78 | 1.58 / 0.23 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 6468.66 | 12454.66 | 0 | 0.29 / — | 0.09 / — |
| BCL ImmutableList | 134374.22 | 202959.44 | 0 | 6.01 / — | 1.87 / — |
| **ValueArray** | 22376.98 | 32656.40 | 0 | 1.00 / — | 0.31 / — |
| **ValueList** | 72000.10 | 25845.93 | 0 | 3.22 / — | 1.00 / — |
| Badeend | 5334.18 | 5847.67 | 0 | 0.24 / — | 0.07 / — |
| Trees | 135936.50 | 225650.84 | 0 | 6.07 / — | 1.89 / — |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 521.79 | 578.62 | 0 | 1.00 / — | <0.01 / — |
| BCL ImmutableList | 1073851.68 | 5578213.14 | 0 | 2065.13 / — | 4.88 / — |
| **ValueArray** | 519.99 | 227.24 | 0 | 1.00 / — | <0.01 / — |
| **ValueList** | 220072.20 | 159269.02 | 0 | 423.22 / — | 1.00 / — |
| Badeend | 508.64 | 165.79 | 0 | 0.98 / — | <0.01 / — |
| Trees | 1546341.50 | 770455.65 | 0 | 2973.78 / — | 7.03 / — |

**Indexed access (per access)**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 0.87 | 0.65 | 0 | 0.69 / — | 0.02 / — |
| BCL ImmutableList | 25.29 | 5.75 | 0 | 20.06 / — | 0.54 / — |
| **ValueArray** | 1.26 | 6.36 | 0 | 1.00 / — | 0.03 / — |
| **ValueList** | 46.72 | 17.28 | 0 | 37.07 / — | 1.00 / — |
| Badeend | 13.56 | 89.27 | 0 | 10.76 / — | 0.29 / — |
| Trees | 159.75 | 278.78 | 0 | 126.73 / — | 3.42 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 7507.39 | 44793.69 | 16408 | 1.44 / 1.00 | 60.80 / 146.50 |
| BCL ImmutableList | 93.48 | 348.85 | 72 | 0.02 / <0.01 | 0.76 / 0.64 |
| **ValueArray** | 5216.64 | 17328.20 | 16448 | 1.00 / 1.00 | 42.25 / 146.86 |
| **ValueList** | 123.47 | 100.14 | 112 | 0.02 / 0.01 | 1.00 / 1.00 |
| Badeend | 5604.67 | 19871.46 | 16456 | 1.07 / 1.00 | 45.39 / 146.93 |
| Trees | 1399.74 | 4464.92 | 464 | 0.27 / 0.03 | 11.34 / 4.14 |

### Sets

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 61167.38 | 358979.02 | 5704 | 1.80 / 0.99 | 0.43 / 0.04 |
| BCL FrozenSet | 629858.58 | 1498516.77 | 175304 | 18.51 / 30.31 | 4.47 / 1.12 |
| **ValueSet** | 34028.47 | 449906.30 | 5784 | 1.00 / 1.00 | 0.24 / 0.04 |
| **ValueHashSet** | 140801.94 | 3468342.73 | 155880 | 4.14 / 26.95 | 1.00 / 1.00 |
| Badeend | 340327.03 | 1531232.19 | 77896 | 10.00 / 13.47 | 2.42 / 0.50 |
| Trees | 397104.61 | 242949.11 | 4808 | 11.67 / 0.83 | 2.82 / 0.03 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 5487373.81 | 20477342.92 | 229456 | 0.98 / 1.00 | 43.21 / 2.94 |
| BCL FrozenSet | 581155.94 | 822441.58 | 175241 | 0.10 / 0.76 | 4.58 / 2.25 |
| **ValueSet** | 5606637.01 | 4125330.26 | 229488 | 1.00 / 1.00 | 44.15 / 2.94 |
| **ValueHashSet** | 127000.78 | 70754.38 | 77936 | 0.02 / 0.34 | 1.00 / 1.00 |
| Badeend | 231869.26 | 913283.21 | 77896 | 0.04 / 0.34 | 1.83 / 1.00 |
| Trees | 23137419.10 | 77570850.60 | 344240 | 4.13 / 1.50 | 182.18 / 4.42 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 1370588.35 | 1829605.58 | 0 | 1.03 / — | 29.09 / — |
| BCL FrozenSet | 8765.40 | 51842.97 | 0 | 0.01 / — | 0.19 / — |
| **ValueSet** | 1331912.31 | 2951304.63 | 0 | 1.00 / — | 28.27 / — |
| **ValueHashSet** | 47120.30 | 224232.39 | 0 | 0.04 / — | 1.00 / — |
| Badeend | 18570.34 | 30804.82 | 0 | 0.01 / — | 0.39 / — |
| Trees | 426694.53 | 733415.14 | 0 | 0.32 / — | 9.06 / — |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 6310879.78 | 23871479.47 | 78040 | 2.39 / — | 73.87 / — |
| BCL FrozenSet | 227848.88 | 881064.03 | 0 | 0.09 / — | 2.67 / — |
| **ValueSet** | 2637703.99 | 2847870.37 | 0 | 1.00 / — | 30.88 / — |
| **ValueHashSet** | 85429.38 | 11418.15 | 0 | 0.03 / — | 1.00 / — |
| Badeend | 64772.72 | 106987.40 | 0 | 0.02 / — | 0.76 / — |
| Trees | 11329637.16 | 12443569.69 | 131752 | 4.30 / — | 132.62 / — |

**Membership lookup (50% hits)**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 122.57 | 721.13 | 0 | 1.18 / — | 5.72 / — |
| BCL FrozenSet | 14.96 | 57.22 | 0 | 0.14 / — | 0.70 / — |
| **ValueSet** | 103.86 | 166.99 | 0 | 1.00 / — | 4.85 / — |
| **ValueHashSet** | 21.43 | 49.14 | 0 | 0.21 / — | 1.00 / — |
| Badeend | 164.89 | 239.01 | 0 | 1.59 / — | 7.69 / — |
| Trees | 2052.72 | 8053.32 | 136 | 19.76 / — | 95.79 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 1819.46 | 4650.04 | 832 | 0.99 / 0.96 | 0.05 / 0.01 |
| BCL FrozenSet | 1389972.41 | 18946411.44 | 175248 | 759.90 / 202.83 | 36.23 / 2.25 |
| **ValueSet** | 1829.15 | 5869.40 | 864 | 1.00 / 1.00 | 0.05 / 0.01 |
| **ValueHashSet** | 38368.94 | 249503.52 | 77936 | 20.98 / 90.20 | 1.00 / 1.00 |
| Badeend | 115503.18 | 476513.87 | 77896 | 63.15 / 90.16 | 3.01 / 1.00 |
| Trees | 4499.34 | 1266.74 | 824 | 2.46 / 0.95 | 0.12 / 0.01 |

### Dictionaries

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 18196.85 | 139120.96 | 3176 | 0.41 / 0.96 | 0.08 / 0.02 |
| BCL FrozenDictionary | 1399307.58 | 5865331.79 | 243904 | 31.44 / 73.47 | 5.91 / 1.25 |
| **ValueDictionary** | 44512.28 | 115739.01 | 3320 | 1.00 / 1.00 | 0.19 / 0.02 |
| **ValueHashDictionary** | 236676.38 | 759192.55 | 194833 | 5.32 / 58.68 | 1.00 / 1.00 |
| Badeend (reusable) | 473809.97 | 721719.20 | 194672 | 10.64 / 58.64 | 2.00 / 1.00 |
| ImTools | 12471.43 | 16710.40 | 5080 | 0.28 / 1.53 | 0.05 / 0.03 |
| Trees | 495461.68 | 2406172.41 | 11584 | 11.13 / 3.49 | 2.09 / 0.06 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 6429008.89 | 8200354.11 | 229448 | 0.89 / 1.00 | 20.64 / 2.35 |
| BCL FrozenDictionary | 2057739.71 | 10776169.20 | 469215 | 0.29 / 2.04 | 6.61 / 4.82 |
| **ValueDictionary** | 7196129.90 | 13791462.28 | 229480 | 1.00 / 1.00 | 23.10 / 2.36 |
| **ValueHashDictionary** | 311513.83 | 635047.82 | 97432 | 0.04 / 0.42 | 1.00 / 1.00 |
| Badeend | 131062.56 | 856846.94 | 97336 | 0.02 / 0.42 | 0.42 / 1.00 |
| ImTools | 7936925.59 | 25237910.87 | 1359120 | 1.10 / 5.92 | 25.48 / 13.95 |
| Trees | 21297403.47 | 38461746.22 | 390264 | 2.96 / 1.70 | 68.37 / 4.01 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1485034.18 | 8271100.80 | 0 | 1.44 / — | 58.75 / — |
| BCL FrozenDictionary | 18022.11 | 18697.55 | 0 | 0.02 / — | 0.71 / — |
| **ValueDictionary** | 1028247.12 | 9669853.20 | 0 | 1.00 / — | 40.68 / — |
| **ValueHashDictionary** | 25275.51 | 30781.69 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 25668.27 | 20591.03 | 0 | 0.02 / — | 1.02 / — |
| ImTools | 908818.64 | 8807300.96 | 176 | 0.88 / — | 35.96 / — |
| Trees | 433260.88 | 490922.15 | 0 | 0.42 / — | 17.14 / — |

**Key lookup (50% hits)**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 109.69 | 147.54 | 0 | 1.48 / — | 7.13 / — |
| BCL FrozenDictionary | 120.07 | 2092.85 | 0 | 1.62 / — | 7.80 / — |
| **ValueDictionary** | 74.27 | 341.98 | 0 | 1.00 / — | 4.82 / — |
| **ValueHashDictionary** | 15.39 | 23.74 | 0 | 0.21 / — | 1.00 / — |
| Badeend | 14.21 | 15.16 | 0 | 0.19 / — | 0.92 / — |
| ImTools | 133.42 | 642.38 | 0 | 1.80 / — | 8.67 / — |
| Trees | 1641.33 | 981.07 | 136 | 22.10 / — | 106.63 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 3726.45 | 6414.68 | 432 | 4.63 / 0.93 | 0.03 / <0.01 |
| BCL FrozenDictionary | 1505152.30 | 5023666.20 | 243904 | 1870.26 / 525.66 | 13.68 / 2.50 |
| **ValueDictionary** | 804.78 | 680.26 | 464 | 1.00 / 1.00 | 0.01 / <0.01 |
| **ValueHashDictionary** | 110042.23 | 576669.36 | 97400 | 136.74 / 209.91 | 1.00 / 1.00 |
| Badeend | 150261.13 | 737137.12 | 97336 | 186.71 / 209.78 | 1.37 / 1.00 |
| ImTools | 235.31 | 240.88 | 200 | 0.29 / 0.43 | <0.01 / <0.01 |
| Trees | 9626.42 | 9004.39 | 1824 | 11.96 / 3.93 | 0.09 / 0.02 |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 5161126.38 | 16011032.57 | 0 | 2.39 / — | 95.01 / — |
| BCL FrozenDictionary | 51201.12 | 35320.68 | 0 | 0.02 / — | 0.94 / — |
| **ValueDictionary** | 2161633.44 | 2862392.07 | 0 | 1.00 / — | 39.79 / — |
| **ValueHashDictionary** | 54320.98 | 6348.96 | 0 | 0.03 / — | 1.00 / — |
| Badeend | 48653.09 | 31884.56 | 0 | 0.02 / — | 0.90 / — |
| ImTools | 1345822.19 | 3629842.09 | 176 | 0.62 / — | 24.78 / — |
| Trees | 7572607.94 | 4868104.11 | 557056 | 3.50 / — | 139.40 / — |


<!-- competitive:end -->

## Retained memory

After 64 updates to a 4,096-entry dictionary, we kept either the latest snapshot or all 65 snapshots. Each figure is the median of five managed heap differences measured with forced GC. Peak usage and cumulative allocations are separate measures.

| Implementation | Latest only (B) | All 65 (B) |
|---|---:|---:|
| BCL Immutable | 229448 | 257736 |
| BCL Frozen | 113752 | 7392344 |
| ValueDictionary | 229480 | 259792 |
| ValueHashDictionary | 97432 | 6328376 |
| Badeend | 97368 | 6324240 |
| ImTools | 197680 | 233952 |
| Trees | 128568 | 190608 |

[All dictionary retention samples](../benchmark-retained-e38b863.json)

## Historical measurements (2026-12-17)

The following measurements describe an earlier build. The current run covers the comparisons and dictionary retention above. [CSV](../benchmark-results-50022650896-competitive.csv) · [CI](https://github.com/Immutive/ValueCollections/actions/runs/50022650896) · [Original inputs and conditions](https://github.com/Immutive/Immutive/blob/bf5b819b26eab92ff19ff07c4c7292fe88e8c0a49b09df7ff73151f944d26e41/products/ValueCollections/docs/en/benchmarks.md)


### Ownership transfer

Includes source construction. Transfer-only allocations at N32 and N4096 are 40 B for Array, 104 B for HashSet and 128 B for Dictionary. Source construction still costs time.

| Type | Copy mean ± Error (µs) | Move mean ± Error (µs) | Copy (allocated) | Move (allocated) |
|---|---:|---:|---:|---:|
| Array | 1.692 ± 1.701 | 0.794 ± 0.936 | 32.09 KiB | 16.06 KiB |
| HashSet | 29.125 ± 17.843 | 25.424 ± 2.804 | 152.18 KiB | 76.17 KiB |
| Dictionary | 58.984 ± 8.757 | 23.225 ± 6.975 | 190.23 KiB | 95.20 KiB |

### Ordered snapshots (same run)

| Implementation | Latest only (B) | All 65 (B) |
|---|---:|---:|
| BCL OrderedDictionary | 97376 | 6324760 |
| ValueOrderedDictionary | 130296 | 8463024 |
| ValueSortedArrayDictionary | 32960 | 2140864 |

[Raw retained-memory samples](../benchmark-retained-50022650896.json).

### Focused comparisons (earlier run)

Frozen compares a reproduction of the old path; SortedArray/Ordered compare constructor reconstruction, not the previous binary.

| Operation | Reference mean ± Error (µs) | Optimized mean ± Error (µs) | Reference / optimized allocation |
|---|---:|---:|---|
| Hash dictionary interface / native equality | 20.513 ± 1.989 | 18.194 ± 2.779 | 0 / 0 B |
| Frozen dictionary replacement | 393.791 ± 311.084 | 88.197 ± 16.191 | 986892 / 243912 B |
| Sorted array dictionary Build | 206.100 ± 6.887 | 84.302 ± 15.499 | 452978 / 110760 B |
| Ordered dictionary Build | 37.492 ± 2.362 | 11.917 ± 1.652 | 130264 / 130264 B |

Ordered direct construction is 34.978 µs versus BCL 17.965 µs (errors 5.767 and 1.566 µs). The array equality profile compares both default and modulo-17 policies at 32 and 4096 entries, equal and last-different inputs: mean ValueArray/BCL ratios 1.00–1.41, all zero allocation. [Array profile](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857442).

### Builder comparison with matched output contracts

4096 dictionary entries, 16 existing-value replacements, including builder creation and final snapshot. Same-run ShortRun means. Ratios normalize to ValueHashDictionary separately for each output contract.

| Implementation / operation | µs | Error (µs) | B/op | Time ratio | Allocation ratio |
|---|---:|---:|---:|---:|---:|
| ValueHashDictionary MoveToImmutable | 20.241 | 39.169 | 97562 | 1.00 | 1.00 |
| Badeend Build | 24.620 | 6.415 | 97336 | 1.22 | 1.00 |
| ValueHashDictionary Build | 61.664 | 10.554 | 194837 | 1.00 | 1.00 |
| Badeend ToValueDictionary | 39.469 | 3.419 | 194672 | 0.64 | 1.00 |

Persistent ValueDictionary Build: 2.023 µs (3320 B/op); MoveToImmutable: 2.034 µs (3320 B/op). Account for measurement uncertainty when interpreting mean rankings. MoveToImmutable resets the builder, whereas Badeend Build ends editing. [Measurement log](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857631)

### Ordered and sorted equality fast paths

Two independent equal 4096-entry collections of integers, same ordering and equality policies. ShortRun on one hosted runner. Shared means the public ValueEquality lookup/enumeration path; Native means direct positional or sorted-order traversal. Different ordering identities and cross-representation comparisons retain the shared path.

| Type | Shared mean ± Error (µs) | Native mean ± Error (µs) | Shared / Native allocation |
|---|---:|---:|---:|
| Ordered dictionary | 11.878 ± 0.091 | 6.864 ± 0.260 | 0 / 0 B |
| Sorted array dictionary | 180.618 ± 0.940 | 18.114 ± 0.362 | 0 / 0 B |
| Sorted set | 190.686 ± 27.524 | 77.773 ± 1.869 | 64 / 0 B |
| Sorted tree dictionary | 345.306 ± 2.972 | 56.964 ± 3.232 | 56 / 0 B |

Error is BenchmarkDotNet's reported interval half-width, not standard deviation. The measurements are not a precise speedup guarantee. [Measurement](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857531). An earlier same-run ordered comparison was 20.244 vs 9.810 µs, neither allocated ([log](https://github.com/Immutive/ValueCollections/actions/runs/49792986740/job/153405222989)).

### Frozen equality — earlier measurements

| Type | Shared (µs) | Native (µs) | Shared / Native time | Shared / Native allocation |
|---|---:|---:|---:|---:|
| FrozenSet | 9.453 | 7.079 | 1.34 | 32 / 0 B |
| FrozenDictionary | 24.020 | 18.243 | 1.32 | 40 / 0 B |

[Set](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857539) · [Dictionary](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857631)

### Record snapshot workload

Case-insensitive string keys and records; size and edit count are varied. String hash randomization can change persistent-tree shapes and allocation counts between processes. Each operation produces the resulting snapshot. Compare only within the same size/edit count. Retained samples exclude prebuilt keys and records.

| Size | Updates | Method | Mean (µs) | Error (µs) | B/op |
| ---: | ---: | --- | ---: | ---: | ---: |
| 128 | 1 | BclPersistent | 0.167 | 0.013 | 360 |
| 128 | 1 | ValuePersistent | 0.160 | 0.007 | 328 |
| 128 | 1 | ValueHash | 1.112 | 0.028 | 3848 |
| 128 | 1 | PersistentBuilder | 0.138 | 0.015 | 312 |
| 128 | 1 | HashBuilder | 2.199 | 0.167 | 7728 |
| 128 | 16 | BclPersistent | 2.772 | 0.122 | 5504 |
| 128 | 16 | ValuePersistent | 2.625 | 0.006 | 5504 |
| 128 | 16 | ValueHash | 17.306 | 5.727 | 61568 |
| 128 | 16 | PersistentBuilder | 1.798 | 0.152 | 2360 |
| 128 | 16 | HashBuilder | 2.509 | 0.245 | 7728 |
| 4096 | 1 | BclPersistent | 0.145 | 0.009 | 296 |
| 4096 | 1 | ValuePersistent | 0.079 | 0.002 | 136 |
| 4096 | 1 | ValueHash | 65.050 | 0.875 | 136300 |
| 4096 | 1 | PersistentBuilder | 0.203 | 0.016 | 504 |
| 4096 | 1 | HashBuilder | 121.904 | 4.847 | 272664 |
| 4096 | 16 | BclPersistent | 3.410 | 0.139 | 7040 |
| 4096 | 16 | ValuePersistent | 3.807 | 0.211 | 8576 |
| 4096 | 16 | ValueHash | 867.914 | 13.126 | 2180807 |
| 4096 | 16 | PersistentBuilder | 2.359 | 0.294 | 3832 |
| 4096 | 16 | HashBuilder | 108.565 | 4.102 | 272664 |

| Storage | Latest only (B) | All 65 (B) |
| --- | ---: | ---: |
| persistent | 262280 | 296400 |
| hash | 136320 | 8858352 |

[Analysis profile](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857370)

### Reproduction and sources

Check out the measured commit and use the profiles and filters in the benchmark guide. Record measurements of current code as a separate run. Hosted runner measurements are not performance guarantees.

- [142-case measurement](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7753030395)
- [#34](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7763990655), [#35](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764321462), [#36](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764530292), [#37](https://github.com/Immutive/ValueCollections/issues/37), [#38](https://github.com/Immutive/ValueCollections/issues/38)
- [Benchmark guide](https://github.com/Immutive/ValueCollections/blob/main/benchmarks/README.md)
