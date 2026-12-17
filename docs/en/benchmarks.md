# Benchmarks and competitive comparison

[日本語](../ja/benchmarks.md) · [Complexity](complexity.md) · [Historical 142 cases (CSV)](../benchmark-results-49669180104.csv)

[Current competitive CSV](../benchmark-results-49949086292-competitive.csv) · [CI](https://github.com/Immutive/ValueCollections/actions/runs/49949086292)

## Measurement conditions

Development measurements on 2026-12-17, run 49949086292, product code main 45f06ab8, .NET 10.0.16, SDK 10.0.405, BenchmarkDotNet 0.15.8, Linux x64. Competitors: BCL, Badeend.ValueCollections 0.3.2, ImTools.dll 4.0.0, TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74. ShortRun: one launch, three warmups and three measurements. Error is the 99.9% confidence interval half-width. Hosted CPUs by profile: competitive-sequence — AMD EPYC 9V74; competitive-dictionary — AMD EPYC 9V74; ownership — AMD EPYC 9V45; ordered — Intel Xeon 6975P-C; competitive-set — AMD EPYC 7763; equality-paths — Intel Xeon 6975P-C; analysis — AMD EPYC 7763. Competitive workload: 4096 int entries, seed 42; lookup normalized per operation from 64 operations (50% hits for dictionaries and sets). Batches include 16 edits and final snapshot creation. Equality compares independently constructed equal contents, not BCL reference equality. Do not calculate speedups across CPUs. The measured merge commit is [8e9ae0c3](https://github.com/Immutive/ValueCollections/commit/8e9ae0c33cf462f0d32ac7d0086abb946b0563053c5c2ac4e6f16e4b3f3bd5e9); its entire tree matches main 45f06ab8.

## Choosing storage

Consider persistent storage for frequent edits and retained histories, hash/frozen storage for read-heavy workloads, and arrays for contiguous sequences. See the array equality and competitive profiles for the measured costs under their respective workloads. Competitors win some operations; no universal superiority is claimed. Reusable Build differs from terminal competitor Build. External UnsafeMoveFrom requires exclusive ownership.

## Competitive comparison by operation (114 cases)

For each operation, normalize separately to the two ValueCollections storage implementations (1.00). Ratios are candidate / reference; lower is better. Each ratio cell is time ratio / allocation ratio. A zero allocation denominator is shown as —; compare measured B/op instead. Time is ns/op, and Error is the 99.9% confidence interval half-width. Bold rows identify references. Do not compare ratios across operations or CPUs. Dictionary batch compares reusable Badeend output; sequence and set batch use the benchmark’s terminal Badeend output, not an identical builder lifecycle.

<!-- competitive:start -->

### Sequences

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 813.10 | 1082.73 | 16440 | 0.51 / 0.50 | 0.92 / 13.01 |
| BCL ImmutableList | 808.23 | 35.64 | 1176 | 0.50 / 0.04 | 0.91 / 0.93 |
| **ValueArray** | 1606.85 | 1000.88 | 32888 | 1.00 / 1.00 | 1.81 / 26.02 |
| **ValueList** | 887.40 | 80.30 | 1264 | 0.55 / 0.04 | 1.00 / 1.00 |
| Badeend | 873.74 | 744.34 | 16456 | 0.54 / 0.50 | 0.98 / 13.02 |
| Trees | 1536.86 | 91.87 | 520 | 0.96 / 0.02 | 1.73 / 0.41 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 672.61 | 381.35 | 16408 | 0.89 / 1.00 | 0.02 / 0.08 |
| BCL ImmutableList | 42641.09 | 3963.66 | 196632 | 56.13 / 11.95 | 1.00 / 1.00 |
| **ValueArray** | 759.74 | 638.62 | 16448 | 1.00 / 1.00 | 0.02 / 0.08 |
| **ValueList** | 42791.99 | 1696.18 | 196672 | 56.32 / 11.96 | 1.00 / 1.00 |
| Badeend | 749.62 | 1066.09 | 16456 | 0.99 / 1.00 | 0.02 / 0.08 |
| Trees | 94436.59 | 4183.95 | 45776 | 124.30 / 2.78 | 2.21 / 0.23 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1210.68 | 5.20 | 0 | 0.96 / — | 0.04 / — |
| BCL ImmutableList | 25645.13 | 1644.84 | 0 | 20.34 / — | 0.93 / — |
| **ValueArray** | 1260.58 | 626.44 | 0 | 1.00 / — | 0.05 / — |
| **ValueList** | 27666.51 | 1301.29 | 0 | 21.95 / — | 1.00 / — |
| Badeend | 1508.12 | 85.57 | 0 | 1.20 / — | 0.05 / — |
| Trees | 38027.37 | 403.35 | 0 | 30.17 / — | 1.37 / — |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 227.20 | 4.56 | 0 | 0.98 / — | <0.01 / — |
| BCL ImmutableList | 72362.85 | 15931.47 | 0 | 311.03 / — | 0.94 / — |
| **ValueArray** | 232.65 | 8.94 | 0 | 1.00 / — | <0.01 / — |
| **ValueList** | 76651.06 | 5461.42 | 0 | 329.46 / — | 1.00 / — |
| Badeend | 260.24 | 23.64 | 0 | 1.12 / — | <0.01 / — |
| Trees | 535361.49 | 88448.44 | 0 | 2301.11 / — | 6.98 / — |

**Indexed access (per access)**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 0.40 | 0.05 | 0 | 0.88 / — | 0.04 / — |
| BCL ImmutableList | 9.42 | 2.51 | 0 | 20.90 / — | 0.92 / — |
| **ValueArray** | 0.45 | 0.13 | 0 | 1.00 / — | 0.04 / — |
| **ValueList** | 10.21 | 0.65 | 0 | 22.65 / — | 1.00 / — |
| Badeend | 0.66 | 0.07 | 0 | 1.47 / — | 0.07 / — |
| Trees | 59.56 | 3.57 | 0 | 132.17 / — | 5.83 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 562.51 | 290.63 | 16408 | 0.84 / 1.00 | 22.60 / 146.50 |
| BCL ImmutableList | 18.49 | 2.46 | 72 | 0.03 / <0.01 | 0.74 / 0.64 |
| **ValueArray** | 671.93 | 455.02 | 16448 | 1.00 / 1.00 | 27.00 / 146.86 |
| **ValueList** | 24.89 | 6.41 | 112 | 0.04 / 0.01 | 1.00 / 1.00 |
| Badeend | 640.51 | 325.59 | 16456 | 0.95 / 1.00 | 25.74 / 146.93 |
| Trees | 546.45 | 13.91 | 464 | 0.81 / 0.03 | 21.96 / 4.14 |

### Sets

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 3703.80 | 602.02 | 5704 | 0.96 / 0.99 | 0.55 / 0.04 |
| BCL FrozenSet | 73881.91 | 11736.65 | 175304 | 19.20 / 30.31 | 11.00 / 1.12 |
| **ValueSet** | 3847.53 | 848.30 | 5784 | 1.00 / 1.00 | 0.57 / 0.04 |
| **ValueHashSet** | 6716.04 | 14239.96 | 155880 | 1.75 / 26.95 | 1.00 / 1.00 |
| Badeend | 21412.88 | 3957.15 | 77896 | 5.57 / 13.47 | 3.19 / 0.50 |
| Trees | 17336.10 | 4873.22 | 4776 | 4.51 / 0.83 | 2.58 / 0.03 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 916558.44 | 160891.76 | 229456 | 1.01 / 1.00 | 36.66 / 2.94 |
| BCL FrozenSet | 71030.11 | 4283.93 | 175208 | 0.08 / 0.76 | 2.84 / 2.25 |
| **ValueSet** | 906187.51 | 32844.15 | 229488 | 1.00 / 1.00 | 36.24 / 2.94 |
| **ValueHashSet** | 25003.87 | 2515.15 | 77936 | 0.03 / 0.34 | 1.00 / 1.00 |
| Badeend | 19771.90 | 8468.57 | 77896 | 0.02 / 0.34 | 0.79 / 1.00 |
| Trees | 4108367.03 | 484684.31 | 344240 | 4.53 / 1.50 | 164.31 / 4.42 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 72677.86 | 27603.62 | 0 | 0.99 / — | 18.88 / — |
| BCL FrozenSet | 1360.84 | 146.38 | 0 | 0.02 / — | 0.35 / — |
| **ValueSet** | 73497.71 | 9717.22 | 0 | 1.00 / — | 19.10 / — |
| **ValueHashSet** | 3848.81 | 131.17 | 0 | 0.05 / — | 1.00 / — |
| Badeend | 3873.85 | 398.22 | 0 | 0.05 / — | 1.01 / — |
| Trees | 83346.26 | 20808.40 | 0 | 1.13 / — | 21.66 / — |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 427220.56 | 20560.12 | 78040 | 1.25 / — | 21.27 / — |
| BCL FrozenSet | 9694.55 | 267.29 | 0 | 0.03 / — | 0.48 / — |
| **ValueSet** | 341874.54 | 27260.96 | 0 | 1.00 / — | 17.02 / — |
| **ValueHashSet** | 20083.86 | 352.93 | 0 | 0.06 / — | 1.00 / — |
| Badeend | 15016.75 | 1315.46 | 0 | 0.04 / — | 0.75 / — |
| Trees | 1967703.65 | 666093.61 | 131752 | 5.76 / — | 97.97 / — |

**Membership lookup (50% hits)**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 14.67 | 0.18 | 0 | 0.94 / — | 4.44 / — |
| BCL FrozenSet | 2.54 | 0.08 | 0 | 0.16 / — | 0.77 / — |
| **ValueSet** | 15.60 | 1.05 | 0 | 1.00 / — | 4.72 / — |
| **ValueHashSet** | 3.30 | 0.04 | 0 | 0.21 / — | 1.00 / — |
| Badeend | 2.10 | 0.37 | 0 | 0.13 / — | 0.64 / — |
| Trees | 415.39 | 59.11 | 136 | 26.63 / — | 125.72 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 319.37 | 48.90 | 832 | 0.99 / 0.96 | 0.09 / 0.01 |
| BCL FrozenSet | 78946.99 | 5181.82 | 175248 | 244.24 / 202.83 | 22.14 / 2.25 |
| **ValueSet** | 323.23 | 66.03 | 864 | 1.00 / 1.00 | 0.09 / 0.01 |
| **ValueHashSet** | 3565.58 | 8479.97 | 77936 | 11.03 / 90.20 | 1.00 / 1.00 |
| Badeend | 22783.76 | 12231.38 | 77896 | 70.49 / 90.16 | 6.39 / 1.00 |
| Trees | 1239.83 | 303.27 | 824 | 3.84 / 0.95 | 0.35 / 0.01 |

### Dictionaries

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1885.57 | 170.34 | 3176 | 1.02 / 0.96 | 0.07 / 0.02 |
| BCL FrozenDictionary | 77777.49 | 8563.62 | 243904 | 41.95 / 73.47 | 3.00 / 1.25 |
| **ValueDictionary** | 1853.91 | 230.27 | 3320 | 1.00 / 1.00 | 0.07 / 0.02 |
| **ValueHashDictionary** | 25926.17 | 6789.03 | 194837 | 13.98 / 58.69 | 1.00 / 1.00 |
| Badeend (reusable) | 30290.04 | 7663.12 | 194672 | 16.34 / 58.64 | 1.17 / 1.00 |
| ImTools | 2124.05 | 505.10 | 5080 | 1.15 / 1.53 | 0.08 / 0.03 |
| Trees | 28823.74 | 3498.43 | 11552 | 15.55 / 3.48 | 1.11 / 0.06 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 871959.52 | 80004.73 | 229448 | 0.98 / 1.00 | 34.42 / 2.36 |
| BCL FrozenDictionary | 169244.35 | 62105.56 | 469186 | 0.19 / 2.04 | 6.68 / 4.82 |
| **ValueDictionary** | 886780.10 | 564019.99 | 229480 | 1.00 / 1.00 | 35.00 / 2.36 |
| **ValueHashDictionary** | 25335.31 | 2690.06 | 97400 | 0.03 / 0.42 | 1.00 / 1.00 |
| Badeend | 15322.63 | 1989.35 | 97336 | 0.02 / 0.42 | 0.60 / 1.00 |
| ImTools | 1084910.77 | 193804.10 | 1359120 | 1.22 / 5.92 | 42.82 / 13.95 |
| Trees | 3395680.52 | 741519.22 | 390232 | 3.83 / 1.70 | 134.03 / 4.01 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 81607.83 | 12603.53 | 0 | 0.94 / — | 25.82 / — |
| BCL FrozenDictionary | 5412.07 | 632.09 | 0 | 0.06 / — | 1.71 / — |
| **ValueDictionary** | 86507.35 | 7953.84 | 0 | 1.00 / — | 27.37 / — |
| **ValueHashDictionary** | 3160.23 | 91.29 | 0 | 0.04 / — | 1.00 / — |
| Badeend | 4057.40 | 1475.08 | 0 | 0.05 / — | 1.28 / — |
| ImTools | 61656.19 | 54805.23 | 176 | 0.71 / — | 19.51 / — |
| Trees | 69718.74 | 8390.91 | 0 | 0.81 / — | 22.06 / — |

**Key lookup (50% hits)**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 12.82 | 0.79 | 0 | 0.96 / — | 3.82 / — |
| BCL FrozenDictionary | 2.97 | 0.28 | 0 | 0.22 / — | 0.88 / — |
| **ValueDictionary** | 13.38 | 4.29 | 0 | 1.00 / — | 3.99 / — |
| **ValueHashDictionary** | 3.35 | 0.37 | 0 | 0.25 / — | 1.00 / — |
| Badeend | 2.43 | 0.40 | 0 | 0.18 / — | 0.73 / — |
| ImTools | 22.79 | 1.86 | 0 | 1.70 / — | 6.80 / — |
| Trees | 340.17 | 6.99 | 136 | 25.42 / — | 101.41 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 168.48 | 46.52 | 432 | 1.02 / 0.93 | 0.01 / <0.01 |
| BCL FrozenDictionary | 79276.77 | 15316.63 | 243904 | 477.71 / 525.66 | 6.35 / 2.50 |
| **ValueDictionary** | 165.95 | 1.79 | 464 | 1.00 / 1.00 | 0.01 / <0.01 |
| **ValueHashDictionary** | 12487.83 | 3643.87 | 97400 | 75.25 / 209.91 | 1.00 / 1.00 |
| Badeend | 17629.52 | 2824.07 | 97336 | 106.23 / 209.78 | 1.41 / 1.00 |
| ImTools | 61.94 | 45.45 | 200 | 0.37 / 0.43 | <0.01 / <0.01 |
| Trees | 2653.65 | 471.50 | 1824 | 15.99 / 3.93 | 0.21 / 0.02 |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 125459.08 | 13743.67 | 0 | 1.06 / — | 7.56 / — |
| BCL FrozenDictionary | 13731.26 | 2761.05 | 0 | 0.12 / — | 0.83 / — |
| **ValueDictionary** | 118807.95 | 16165.65 | 0 | 1.00 / — | 7.16 / — |
| **ValueHashDictionary** | 16594.32 | 6421.75 | 0 | 0.14 / — | 1.00 / — |
| Badeend | 11615.36 | 3361.89 | 0 | 0.10 / — | 0.70 / — |
| ImTools | 212706.50 | 24025.49 | 176 | 1.79 / — | 12.82 / — |
| Trees | 1689649.81 | 185547.28 | 557056 | 14.22 / — | 101.82 / — |

<!-- competitive:end -->

## Ownership transfer

Includes source construction. Transfer-only allocations at N32 and N4096 are 40 B for Array, 104 B for HashSet and 128 B for Dictionary. Source construction still costs time.

| Type | Copy mean ± Error (µs) | Move mean ± Error (µs) | Copy (allocated) | Move (allocated) |
|---|---:|---:|---:|---:|
| Array | 0.690 ± 0.369 | 0.325 ± 0.041 | 32.09 KiB | 16.06 KiB |
| HashSet | 11.080 ± 0.371 | 10.217 ± 4.893 | 152.18 KiB | 76.17 KiB |
| Dictionary | 28.152 ± 5.249 | 10.802 ± 0.560 | 190.23 KiB | 95.20 KiB |

## Retained memory

4096 entries, after 64 updates, median of five managed heap differences across forced GC. Not peak memory or cumulative allocation.

| Implementation | Latest only (B) | All 65 (B) |
|---|---:|---:|
| BCL Immutable | 229448 | 257736 |
| BCL Frozen | 113752 | 7392344 |
| ValueDictionary | 229480 | 259792 |
| ValueHashDictionary | 97432 | 6328376 |
| Badeend | 97368 | 6324240 |
| ImTools | 197680 | 233952 |
| Trees | 128568 | 190608 |

### Ordered snapshots (same run)

| Implementation | Latest only (B) | All 65 (B) |
|---|---:|---:|
| BCL OrderedDictionary | 97376 | 6324760 |
| ValueOrderedDictionary | 130296 | 8463024 |
| ValueSortedArrayDictionary | 32960 | 2140864 |

[Raw retained-memory samples](../benchmark-retained-49949086292.json).

## Focused comparisons (same publication run)

Frozen compares a reproduction of the old path; SortedArray/Ordered compare constructor reconstruction, not the previous binary.

| Operation | Reference mean ± Error (µs) | Optimized mean ± Error (µs) | Reference / optimized allocation |
|---|---:|---:|---|
| Hash dictionary interface / native equality | 17.277 ± 2.655 | 16.594 ± 6.422 | 0 / 0 B |
| Frozen dictionary replacement | 359.997 ± 94.310 | 75.407 ± 18.808 | 986892 / 243912 B |
| Sorted array dictionary Build | 215.364 ± 7.434 | 87.319 ± 5.125 | 452978 / 110760 B |
| Ordered dictionary Build | 41.191 ± 33.956 | 14.013 ± 4.234 | 130264 / 130264 B |

Ordered direct construction is 41.238 µs versus BCL 21.698 µs (errors 4.057 and 3.022 µs). The array equality profile compares both default and modulo-17 policies at 32 and 4096 entries, equal and last-different inputs: mean ValueArray/BCL ratios 0.81–1.20, all zero allocation. [Array profile](https://github.com/Immutive/ValueCollections/actions/runs/49949086292/job/153956187576).

## Builder comparison with matched output contracts

4096 dictionary entries, 16 existing-value replacements, including builder creation and final snapshot. Same-run ShortRun means. Ratios normalize to ValueHashDictionary separately for each output contract.

| Implementation / operation | µs | Error (µs) | B/op | Time ratio | Allocation ratio |
|---|---:|---:|---:|---:|---:|
| ValueHashDictionary MoveToImmutable | 13.521 | 8.774 | 97562 | 1.00 | 1.00 |
| Badeend Build | 17.218 | 8.873 | 97336 | 1.27 | 1.00 |
| ValueHashDictionary Build | 25.926 | 6.789 | 194837 | 1.00 | 1.00 |
| Badeend ToValueDictionary | 30.290 | 7.663 | 194672 | 1.17 | 1.00 |

Persistent ValueDictionary Build: 1.854 µs (3320 B/op); MoveToImmutable: 1.899 µs (3320 B/op). Account for measurement uncertainty when interpreting mean rankings. MoveToImmutable resets the builder, whereas Badeend Build ends editing. [Measurement log](https://github.com/Immutive/ValueCollections/actions/runs/49949086292/job/153956187504)

## Ordered and sorted equality fast paths

Two independent equal 4096-entry collections of integers, same ordering and equality policies. ShortRun on one hosted runner. Shared means the public ValueEquality lookup/enumeration path; Native means direct positional or sorted-order traversal. Different ordering identities and cross-representation comparisons retain the shared path.

| Type | Shared mean ± Error (µs) | Native mean ± Error (µs) | Shared / Native allocation |
|---|---:|---:|---:|
| Ordered dictionary | 11.888 ± 0.207 | 6.846 ± 0.106 | 0 / 0 B |
| Sorted array dictionary | 175.926 ± 4.024 | 18.095 ± 0.859 | 0 / 0 B |
| Sorted set | 188.004 ± 11.466 | 76.571 ± 6.933 | 64 / 0 B |
| Sorted tree dictionary | 363.472 ± 5.517 | 57.130 ± 1.131 | 56 / 0 B |

Error is BenchmarkDotNet's reported interval half-width, not standard deviation. The measured means support the algorithmic improvement, not a precise speedup guarantee. [Measurement](https://github.com/Immutive/ValueCollections/actions/runs/49949086292/job/153956187551). An earlier same-run ordered comparison was 20.244 vs 9.810 µs, neither allocated ([log](https://github.com/Immutive/ValueCollections/actions/runs/49792986740/job/153405222989)).

## Frozen equality — current measurements

| Type | Shared (µs) | Native (µs) | Shared / Native time | Shared / Native allocation |
|---|---:|---:|---:|---:|
| FrozenSet | 14.243 | 10.116 | 1.41 | 32 / 0 B |
| FrozenDictionary | 19.205 | 15.404 | 1.25 | 40 / 0 B |

[Set](https://github.com/Immutive/ValueCollections/actions/runs/49949086292/job/153956187564) · [Dictionary](https://github.com/Immutive/ValueCollections/actions/runs/49949086292/job/153956187504)

## Analysis snapshot workload

Case-insensitive string keys and peak records; size and edit count are varied. String hash randomization can change persistent-tree shapes and allocation counts between processes. Each operation produces the resulting snapshot. Compare only within the same size/edit count. Retained samples exclude prebuilt keys and peak records.

| Size | Updates | Method | Mean (µs) | Error (µs) | B/op |
| ---: | ---: | --- | ---: | ---: | ---: |
| 128 | 1 | BclPersistent | 0.208 | 0.021 | 232 |
| 128 | 1 | ValuePersistent | 0.329 | 0.024 | 520 |
| 128 | 1 | ValueHash | 1.209 | 0.294 | 3848 |
| 128 | 1 | PersistentBuilder | 0.246 | 0.049 | 440 |
| 128 | 1 | HashBuilder | 2.348 | 0.334 | 7728 |
| 128 | 16 | BclPersistent | 3.738 | 0.339 | 5312 |
| 128 | 16 | ValuePersistent | 3.822 | 0.712 | 5568 |
| 128 | 16 | ValueHash | 20.171 | 2.763 | 61568 |
| 128 | 16 | PersistentBuilder | 2.595 | 0.252 | 1976 |
| 128 | 16 | HashBuilder | 3.086 | 0.282 | 7728 |
| 4096 | 1 | BclPersistent | 0.272 | 0.013 | 424 |
| 4096 | 1 | ValuePersistent | 0.223 | 0.033 | 328 |
| 4096 | 1 | ValueHash | 98.637 | 8.874 | 136300 |
| 4096 | 1 | PersistentBuilder | 0.267 | 0.020 | 440 |
| 4096 | 1 | HashBuilder | 170.085 | 19.553 | 272664 |
| 4096 | 16 | BclPersistent | 4.425 | 0.800 | 6336 |
| 4096 | 16 | ValuePersistent | 4.557 | 0.223 | 7232 |
| 4096 | 16 | ValueHash | 1139.866 | 116.421 | 2180807 |
| 4096 | 16 | PersistentBuilder | 3.390 | 0.221 | 3640 |
| 4096 | 16 | HashBuilder | 144.259 | 38.977 | 272664 |

| Storage | Latest only (B) | All 65 (B) |
| --- | ---: | ---: |
| persistent | 262280 | 296144 |
| hash | 136320 | 8858352 |

[Analysis profile](https://github.com/Immutive/ValueCollections/actions/runs/49949086292/job/153956187596)

## Reproduction and sources

Check out the measured commit and use the profiles and filters in the benchmark guide. Record measurements of current code as a separate run. Hosted runner measurements are not performance guarantees.

- [142-case measurement](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7753030395)
- [#34](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7763990655), [#35](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764321462), [#36](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764530292), [#37](https://github.com/Immutive/ValueCollections/issues/37), [#38](https://github.com/Immutive/ValueCollections/issues/38)
- [Benchmark guide](https://github.com/Immutive/ValueCollections/blob/main/benchmarks/README.md)
