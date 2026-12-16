# Benchmarks and competitive comparison

[日本語](../ja/benchmarks.md) · [Complexity](complexity.md) · [Historical 142 cases (CSV)](../benchmark-results-49669180104.csv)

[Current competitive CSV](../benchmark-results-49803664070-competitive.csv) · [CI](https://github.com/Immutive/ValueCollections/actions/runs/49803664070)

## Measurement conditions

Development measurements on 2026-12-16, run 49803664070, product code main dc3e1e09, .NET 10.0.16, SDK 10.0.405, BenchmarkDotNet 0.15.8, Linux x64. Competitors: BCL, Badeend.ValueCollections 0.3.2, ImTools.dll 4.0.0, TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74. ShortRun: one launch, three warmups and three measurements. Error is the 99.9% confidence interval half-width. Hosted CPUs by profile: sequence and array equality — AMD EPYC 7763; set and dictionary — AMD EPYC 9V74; ordered — AMD EPYC 9V45; ownership — Intel Xeon Platinum 8573C. Workload: 4096 int entries, seed 42; lookup normalized per operation from 64 operations (50% hits for dictionaries and sets). Batches include 16 edits and final snapshot creation. Equality compares independently constructed equal contents, not BCL reference equality. Do not calculate speedups across CPUs. Competitive tables use the current candidate rerun; The measured merge commit is [a2887ae6](https://github.com/Immutive/ValueCollections/commit/a2887ae6a7b994ed9efa26b12afca67f7dd4abfd59e91858b4a0941afe9157e9); its product and benchmark inputs match main dc3e1e09.

## Choosing storage

Consider persistent storage for frequent edits and retained histories, hash/frozen storage for read-heavy workloads, and arrays for contiguous sequences. ValueArray equality is close to BCL Span, while Badeend has a lower mean in this run. Competitors win some operations; no universal superiority is claimed. Reusable Build differs from terminal competitor Build. External UnsafeMoveFrom requires exclusive ownership.

## Competitive comparison by operation (114 cases)

For each operation, normalize separately to the two ValueCollections storage implementations (1.00). Ratios are candidate / reference; lower is better. Each ratio cell is time ratio / allocation ratio. A zero allocation denominator is shown as —; compare measured B/op instead. Time is ns/op, and Error is the 99.9% confidence interval half-width. Bold rows identify references. Do not compare ratios across operations or CPUs. Dictionary batch compares reusable Badeend output; sequence and set batch use the benchmark’s terminal Badeend output, not an identical builder lifecycle.

<!-- competitive:start -->

### Sequences

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 896.90 | 689.12 | 16440 | 0.46 / 0.50 | 0.84 / 13.01 |
| BCL ImmutableList | 989.94 | 75.24 | 1176 | 0.50 / 0.04 | 0.93 / 0.93 |
| **ValueArray** | 1964.87 | 4102.40 | 32888 | 1.00 / 1.00 | 1.85 / 26.02 |
| **ValueList** | 1061.45 | 35.01 | 1264 | 0.54 / 0.04 | 1.00 / 1.00 |
| Badeend | 938.07 | 1094.82 | 16456 | 0.48 / 0.50 | 0.88 / 13.02 |
| Trees | 1884.53 | 633.13 | 520 | 0.96 / 0.02 | 1.78 / 0.41 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 757.30 | 113.52 | 16408 | 0.88 / 1.00 | 0.02 / 0.08 |
| BCL ImmutableList | 50194.02 | 2290.45 | 196632 | 58.29 / 11.95 | 1.07 / 1.00 |
| **ValueArray** | 861.17 | 160.45 | 16448 | 1.00 / 1.00 | 0.02 / 0.08 |
| **ValueList** | 47099.67 | 7449.09 | 196672 | 54.69 / 11.96 | 1.00 / 1.00 |
| Badeend | 847.60 | 310.40 | 16456 | 0.98 / 1.00 | 0.02 / 0.08 |
| Trees | 120501.03 | 15311.75 | 45776 | 139.93 / 2.78 | 2.56 / 0.23 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1394.30 | 245.45 | 0 | 1.01 / — | 0.04 / — |
| BCL ImmutableList | 34769.81 | 1645.94 | 0 | 25.19 / — | 1.01 / — |
| **ValueArray** | 1380.12 | 27.91 | 0 | 1.00 / — | 0.04 / — |
| **ValueList** | 34437.04 | 1444.32 | 0 | 24.95 / — | 1.00 / — |
| Badeend | 1718.36 | 267.81 | 0 | 1.25 / — | 0.05 / — |
| Trees | 47735.95 | 765.55 | 0 | 34.59 / — | 1.39 / — |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 330.55 | 98.43 | 0 | 0.98 / — | <0.01 / — |
| BCL ImmutableList | 252808.59 | 10710.91 | 0 | 746.61 / — | 2.47 / — |
| **ValueArray** | 338.61 | 4.83 | 0 | 1.00 / — | <0.01 / — |
| **ValueList** | 102169.26 | 16417.63 | 0 | 301.73 / — | 1.00 / — |
| Badeend | 336.18 | 19.34 | 0 | 0.99 / — | <0.01 / — |
| Trees | 667474.10 | 71821.78 | 0 | 1971.22 / — | 6.53 / — |

**Indexed access (per access)**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 0.64 | 0.40 | 0 | 1.02 / — | 0.06 / — |
| BCL ImmutableList | 11.10 | 1.13 | 0 | 17.77 / — | 0.97 / — |
| **ValueArray** | 0.62 | 0.06 | 0 | 1.00 / — | 0.05 / — |
| **ValueList** | 11.50 | 0.11 | 0 | 18.41 / — | 1.00 / — |
| Badeend | 0.85 | 0.02 | 0 | 1.37 / — | 0.07 / — |
| Trees | 71.28 | 6.48 | 0 | 114.13 / — | 6.20 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 754.53 | 292.65 | 16408 | 0.85 / 1.00 | 23.99 / 146.50 |
| BCL ImmutableList | 22.24 | 4.67 | 72 | 0.03 / <0.01 | 0.71 / 0.64 |
| **ValueArray** | 886.73 | 379.20 | 16448 | 1.00 / 1.00 | 28.20 / 146.86 |
| **ValueList** | 31.45 | 19.29 | 112 | 0.04 / 0.01 | 1.00 / 1.00 |
| Badeend | 946.38 | 748.64 | 16456 | 1.07 / 1.00 | 30.09 / 146.93 |
| Trees | 688.85 | 69.29 | 464 | 0.78 / 0.03 | 21.90 / 4.14 |

### Sets

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 3323.24 | 712.41 | 5704 | 0.99 / 0.99 | 0.43 / 0.04 |
| BCL FrozenSet | 56652.20 | 1544.34 | 175304 | 16.95 / 30.31 | 7.36 / 1.12 |
| **ValueSet** | 3343.09 | 357.08 | 5784 | 1.00 / 1.00 | 0.43 / 0.04 |
| **ValueHashSet** | 7694.94 | 2221.16 | 155880 | 2.30 / 26.95 | 1.00 / 1.00 |
| Badeend | 14863.46 | 1906.31 | 77896 | 4.45 / 13.47 | 1.93 / 0.50 |
| Trees | 12093.09 | 456.04 | 4776 | 3.62 / 0.83 | 1.57 / 0.03 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 754093.96 | 28167.82 | 229456 | 0.99 / 1.00 | 41.23 / 2.94 |
| BCL FrozenSet | 54473.46 | 12717.00 | 175208 | 0.07 / 0.76 | 2.98 / 2.25 |
| **ValueSet** | 764310.09 | 21322.07 | 229488 | 1.00 / 1.00 | 41.78 / 2.94 |
| **ValueHashSet** | 18291.83 | 4021.98 | 77936 | 0.02 / 0.34 | 1.00 / 1.00 |
| Badeend | 12386.04 | 4117.54 | 77896 | 0.02 / 0.34 | 0.68 / 1.00 |
| Trees | 3071272.11 | 397475.93 | 344240 | 4.02 / 1.50 | 167.90 / 4.42 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 54616.39 | 1657.01 | 0 | 1.03 / — | 18.96 / — |
| BCL FrozenSet | 1132.08 | 118.86 | 0 | 0.02 / — | 0.39 / — |
| **ValueSet** | 52905.40 | 1047.27 | 0 | 1.00 / — | 18.37 / — |
| **ValueHashSet** | 2880.02 | 205.85 | 0 | 0.05 / — | 1.00 / — |
| Badeend | 3402.35 | 114.30 | 0 | 0.06 / — | 1.18 / — |
| Trees | 60795.04 | 5603.93 | 0 | 1.15 / — | 21.11 / — |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 265839.35 | 17705.11 | 78040 | 1.80 / — | 18.79 / — |
| BCL FrozenSet | 8417.62 | 109.18 | 0 | 0.06 / — | 0.60 / — |
| **ValueSet** | 147681.01 | 20293.19 | 0 | 1.00 / — | 10.44 / — |
| **ValueHashSet** | 14145.74 | 1845.46 | 0 | 0.10 / — | 1.00 / — |
| Badeend | 9843.33 | 715.75 | 0 | 0.07 / — | 0.70 / — |
| Trees | 1556955.60 | 73638.57 | 131752 | 10.54 / — | 110.07 / — |

**Membership lookup (50% hits)**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 13.22 | 0.46 | 0 | 0.94 / — | 4.82 / — |
| BCL FrozenSet | 2.08 | 0.06 | 0 | 0.15 / — | 0.76 / — |
| **ValueSet** | 14.11 | 4.35 | 0 | 1.00 / — | 5.15 / — |
| **ValueHashSet** | 2.74 | 0.36 | 0 | 0.19 / — | 1.00 / — |
| Badeend | 1.83 | 0.41 | 0 | 0.13 / — | 0.67 / — |
| Trees | 274.79 | 12.80 | 136 | 19.48 / — | 100.29 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 249.01 | 25.80 | 832 | 0.98 / 0.96 | 0.07 / 0.01 |
| BCL FrozenSet | 57259.78 | 11756.32 | 175248 | 225.56 / 202.83 | 16.33 / 2.25 |
| **ValueSet** | 253.85 | 40.38 | 864 | 1.00 / 1.00 | 0.07 / 0.01 |
| **ValueHashSet** | 3507.10 | 2543.33 | 77936 | 13.82 / 90.20 | 1.00 / 1.00 |
| Badeend | 14734.94 | 1781.66 | 77896 | 58.05 / 90.16 | 4.20 / 1.00 |
| Trees | 1024.99 | 89.25 | 824 | 4.04 / 0.95 | 0.29 / 0.01 |

### Dictionaries

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 2380.26 | 274.40 | 3176 | 0.94 / 0.96 | 0.07 / 0.02 |
| BCL FrozenDictionary | 99189.39 | 3146.21 | 243904 | 39.16 / 73.47 | 3.09 / 1.25 |
| **ValueDictionary** | 2533.15 | 164.43 | 3320 | 1.00 / 1.00 | 0.08 / 0.02 |
| **ValueHashDictionary** | 32079.64 | 7800.34 | 194837 | 12.66 / 58.69 | 1.00 / 1.00 |
| Badeend (reusable) | 38091.36 | 2644.14 | 194672 | 15.04 / 58.64 | 1.19 / 1.00 |
| ImTools | 2584.77 | 178.22 | 5080 | 1.02 / 1.53 | 0.08 / 0.03 |
| Trees | 39257.68 | 847.42 | 11552 | 15.50 / 3.48 | 1.22 / 0.06 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1143324.30 | 146546.45 | 229448 | 0.98 / 1.00 | 35.32 / 2.36 |
| BCL FrozenDictionary | 214231.48 | 27576.42 | 469186 | 0.18 / 2.04 | 6.62 / 4.82 |
| **ValueDictionary** | 1167382.41 | 112004.16 | 229480 | 1.00 / 1.00 | 36.06 / 2.36 |
| **ValueHashDictionary** | 32374.08 | 12535.30 | 97400 | 0.03 / 0.42 | 1.00 / 1.00 |
| Badeend | 19280.67 | 1328.99 | 97336 | 0.02 / 0.42 | 0.60 / 1.00 |
| ImTools | 1388675.27 | 199351.78 | 1359120 | 1.19 / 5.92 | 42.89 / 13.95 |
| Trees | 4641886.91 | 322723.87 | 390232 | 3.98 / 1.70 | 143.38 / 4.01 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 116143.14 | 3031.80 | 0 | 1.22 / — | 31.56 / — |
| BCL FrozenDictionary | 7138.42 | 2614.60 | 0 | 0.07 / — | 1.94 / — |
| **ValueDictionary** | 95213.90 | 1587.33 | 0 | 1.00 / — | 25.88 / — |
| **ValueHashDictionary** | 3679.72 | 46.01 | 0 | 0.04 / — | 1.00 / — |
| Badeend | 4729.86 | 107.13 | 0 | 0.05 / — | 1.29 / — |
| ImTools | 73875.25 | 5032.26 | 176 | 0.78 / — | 20.08 / — |
| Trees | 82556.12 | 7432.59 | 0 | 0.87 / — | 22.44 / — |

**Key lookup (50% hits)**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 14.09 | 2.80 | 0 | 0.91 / — | 3.77 / — |
| BCL FrozenDictionary | 3.42 | 0.24 | 0 | 0.22 / — | 0.92 / — |
| **ValueDictionary** | 15.50 | 0.23 | 0 | 1.00 / — | 4.15 / — |
| **ValueHashDictionary** | 3.73 | 0.31 | 0 | 0.24 / — | 1.00 / — |
| Badeend | 2.71 | 0.05 | 0 | 0.17 / — | 0.73 / — |
| ImTools | 28.98 | 2.21 | 0 | 1.87 / — | 7.76 / — |
| Trees | 466.44 | 87.19 | 136 | 30.10 / — | 124.92 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 227.32 | 7.36 | 432 | 0.89 / 0.93 | 0.01 / <0.01 |
| BCL FrozenDictionary | 97144.32 | 21560.87 | 243904 | 381.75 / 525.66 | 6.17 / 2.50 |
| **ValueDictionary** | 254.47 | 27.58 | 464 | 1.00 / 1.00 | 0.02 / <0.01 |
| **ValueHashDictionary** | 15743.53 | 4069.71 | 97400 | 61.87 / 209.91 | 1.00 / 1.00 |
| Badeend | 22274.85 | 2202.48 | 97336 | 87.53 / 209.78 | 1.41 / 1.00 |
| ImTools | 79.61 | 13.71 | 200 | 0.31 / 0.43 | 0.01 / <0.01 |
| Trees | 3454.62 | 181.68 | 1824 | 13.58 / 3.93 | 0.22 / 0.02 |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 158070.00 | 3901.00 | 0 | 0.98 / — | 7.30 / — |
| BCL FrozenDictionary | 18190.00 | 1601.00 | 0 | 0.11 / — | 0.84 / — |
| **ValueDictionary** | 160760.00 | 16577.00 | 0 | 1.00 / — | 7.42 / — |
| **ValueHashDictionary** | 21660.00 | 1352.00 | 0 | 0.13 / — | 1.00 / — |
| Badeend | 15680.00 | 387.00 | 0 | 0.10 / — | 0.72 / — |
| ImTools | 290870.00 | 22489.00 | 176 | 1.81 / — | 13.43 / — |
| Trees | 2268280.00 | 239500.00 | 557056 | 14.11 / — | 104.72 / — |

<!-- competitive:end -->

## Ownership transfer

Includes source construction. Transfer-only allocations at N32 and N4096 are 40 B for Array, 104 B for HashSet and 128 B for Dictionary. Source construction still costs time.

| Type | Copy mean ± Error (µs) | Move mean ± Error (µs) | Copy (allocated) | Move (allocated) |
|---|---:|---:|---:|---:|
| Array | 2.799 ± 7.446 | 1.481 ± 6.513 | 32.09 KB | 16.06 KB |
| HashSet | 27.640 ± 29.397 | 20.302 ± 3.716 | 152.18 KB | 76.17 KB |
| Dictionary | 63.051 ± 38.873 | 24.959 ± 8.179 | 190.23 KB | 95.20 KB |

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

[Raw retained-memory samples](../benchmark-retained-49803664070.json).

## Focused comparisons (same publication run)

Frozen compares a reproduction of the old path; SortedArray/Ordered compare constructor reconstruction, not the previous binary.

| Operation | Reference mean ± Error (µs) | Optimized mean ± Error (µs) | Reference / optimized allocation |
|---|---:|---:|---|
| Hash dictionary interface / native equality | 23.550 ± 2.697 | 21.660 ± 1.352 | 0 / 0 B |
| Frozen dictionary replacement | 425.683 ± 97.296 | 87.126 ± 28.918 | 986892 / 243912 B |
| Sorted array dictionary Build | 179.453 ± 73.643 | 67.781 ± 10.943 | 442.36 / 108.16 KB |
| Ordered dictionary Build | 25.395 ± 7.194 | 7.889 ± 5.514 | 127.21 / 127.21 KB |

Ordered direct construction is 26.83 µs versus BCL 13.43 µs (errors 9.025 and 3.084 µs). The array equality profile compares both default and modulo-17 policies at 32 and 4096 entries, equal and last-different inputs: mean ValueArray/BCL ratios 1.01–1.14, all zero allocation. [Array profile](https://github.com/Immutive/ValueCollections/actions/runs/49803664070/job/153442120783).

## Builder comparison with matched output contracts

4096 dictionary entries, 16 existing-value replacements, including builder creation and final snapshot. Same-run ShortRun means. Ratios normalize to ValueHashDictionary separately for each output contract.

| Implementation / operation | µs | Error (µs) | B/op | Time ratio | Allocation ratio |
|---|---:|---:|---:|---:|---:|
| ValueHashDictionary MoveToImmutable | 15.975 | 1.552 | 97562 | 1.00 | 1.00 |
| Badeend Build | 22.333 | 4.673 | 97336 | 1.40 | 1.00 |
| ValueHashDictionary Build | 32.080 | 7.800 | 194837 | 1.00 | 1.00 |
| Badeend ToValueDictionary | 38.091 | 2.644 | 194672 | 1.19 | 1.00 |

Persistent ValueDictionary Build: 2.533 µs; MoveToImmutable: 2.403 µs; both 3320 B/op. Account for measurement uncertainty when interpreting mean rankings. MoveToImmutable resets the builder, whereas Badeend Build ends editing. [Measurement log](https://github.com/Immutive/ValueCollections/actions/runs/49803664070/job/153442120894)

## Ordered and sorted equality fast paths

Two independent equal 4096-entry collections of integers, same ordering and equality policies. ShortRun on one hosted runner. Shared means the public ValueEquality lookup/enumeration path; Native means direct positional or sorted-order traversal. Different ordering identities and cross-representation comparisons retain the shared path.

| Type | Shared mean ± Error (µs) | Native mean ± Error (µs) | Shared / Native allocation |
|---|---:|---:|---:|
| Ordered dictionary | 10.748 ± 2.301 | 4.711 ± 1.632 | 0 / 0 B |
| Sorted array dictionary | 113.60 ± 30.85 | 13.06 ± 16.35 | 0 / 0 B |
| Sorted set | 128.03 ± 187.261 | 63.54 ± 5.448 | 64 / 0 B |
| Sorted tree dictionary | 292.44 ± 52.27 | 47.88 ± 14.14 | 56 / 0 B |

Error is BenchmarkDotNet's reported interval half-width, not standard deviation. The sorted shared paths have wide intervals; the measurements support the algorithmic improvement, not a precise speedup guarantee. [Measurement](https://github.com/Immutive/ValueCollections/actions/runs/49803664070/job/153442120613). An earlier same-run ordered comparison was 20.244 vs 9.810 µs, neither allocated ([log](https://github.com/Immutive/ValueCollections/actions/runs/49792986740/job/153405222989)).

## Frozen equality — current measurements

| Type | Shared (µs) | Native (µs) | Shared / Native time | Shared / Native allocation |
|---|---:|---:|---:|---:|
| FrozenSet | 11.820 | 8.545 | 1.38 | 32 / 0 B |
| FrozenDictionary | 25.61 | 21.06 | 1.22 | 40 / 0 B |

[Set](https://github.com/Immutive/ValueCollections/actions/runs/49803664070/job/153442120667) · [Dictionary](https://github.com/Immutive/ValueCollections/actions/runs/49803664070/job/153442120894)

## Reproduction and sources

Check out the measured commit and use the profiles and filters in the benchmark guide. Record measurements of current code as a separate run. Hosted runner measurements are not performance guarantees.

- [142-case measurement](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7753030395)
- [#34](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7763990655), [#35](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764321462), [#36](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764530292), [#37](https://github.com/Immutive/ValueCollections/issues/37), [#38](https://github.com/Immutive/ValueCollections/issues/38)
- [Benchmark guide](https://github.com/Immutive/ValueCollections/blob/main/benchmarks/README.md)
