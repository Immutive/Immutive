# Benchmarks and competitive comparison

[日本語](../ja/benchmarks.md) · [Complexity](complexity.md) · [Historical 142 cases (CSV)](../benchmark-results-49669180104.csv)

[Current competitive CSV](../benchmark-results-50014248800-competitive.csv) · [CI](https://github.com/Immutive/ValueCollections/actions/runs/50014248800)

## Measurement conditions

Development measurements on 2026-12-17, run 50014248800, product code main d8afd606, .NET 10.0.16, SDK 10.0.405, BenchmarkDotNet 0.15.8, Linux x64. Competitors: BCL, Badeend.ValueCollections 0.3.2, ImTools.dll 4.0.0, TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74. ShortRun: one launch, three warmups and three measurements. Error is the 99.9% confidence interval half-width. Hosted CPUs by profile: competitive-sequence, competitive-dictionary, competitive-set, equality-paths, analysis — Intel Xeon 6975P-C; ownership, ordered — AMD EPYC 9V74. Competitive workload: 4096 int entries, seed 42; lookup normalized per operation from 64 operations (50% hits for dictionaries and sets). Batches include 16 edits and final snapshot creation. Equality compares independently constructed equal contents, not BCL reference equality. Do not calculate speedups across CPUs. The measured merge commit is [88a913de](https://github.com/Immutive/ValueCollections/commit/88a913de4e7b678712429d0fc5d000253d53c8f4bfcf67498d2bac482bafd1ac); its entire tree matches main d8afd606.

## Choosing storage

Consider persistent storage for frequent edits and retained histories, hash/frozen storage for read-heavy workloads, and arrays for contiguous sequences. See the array equality and competitive profiles for the measured costs under their respective workloads. Competitors win some operations; no universal superiority is claimed. Reusable Build differs from terminal competitor Build. External UnsafeMoveFrom requires exclusive ownership.

## Competitive comparison by operation (114 cases)

For each operation, normalize separately to the two ValueCollections storage implementations (1.00). Ratios are candidate / reference; lower is better. Each ratio cell is time ratio / allocation ratio. A zero allocation denominator is shown as —; compare measured B/op instead. Time is ns/op, and Error is the 99.9% confidence interval half-width. Bold rows identify references. Do not compare ratios across operations or CPUs. Dictionary batch compares reusable Badeend output; sequence and set batch use the benchmark’s terminal Badeend output, not an identical builder lifecycle.

<!-- competitive:start -->

### Sequences

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 769.89 | 90.89 | 16440 | 0.48 / 0.50 | 1.02 / 13.01 |
| BCL ImmutableList | 732.08 | 72.26 | 1176 | 0.45 / 0.04 | 0.97 / 0.93 |
| **ValueArray** | 1619.33 | 706.27 | 32888 | 1.00 / 1.00 | 2.14 / 26.02 |
| **ValueList** | 757.15 | 45.59 | 1264 | 0.47 / 0.04 | 1.00 / 1.00 |
| Badeend | 789.36 | 43.43 | 16456 | 0.49 / 0.50 | 1.04 / 13.02 |
| Trees | 1308.81 | 74.34 | 520 | 0.81 / 0.02 | 1.73 / 0.41 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 677.51 | 37.04 | 16408 | 0.87 / 1.00 | 0.02 / 0.08 |
| BCL ImmutableList | 40435.91 | 54128.53 | 196632 | 51.77 / 11.95 | 1.03 / 1.00 |
| **ValueArray** | 781.00 | 58.99 | 16448 | 1.00 / 1.00 | 0.02 / 0.08 |
| **ValueList** | 39207.03 | 17686.20 | 196672 | 50.20 / 11.96 | 1.00 / 1.00 |
| Badeend | 1528.62 | 1424.16 | 16456 | 1.96 / 1.00 | 0.04 / 0.08 |
| Trees | 88396.31 | 3253.80 | 45776 | 113.18 / 2.78 | 2.25 / 0.23 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1532.99 | 13.72 | 0 | 1.00 / — | 0.06 / — |
| BCL ImmutableList | 24316.24 | 470.93 | 0 | 15.88 / — | 0.97 / — |
| **ValueArray** | 1531.19 | 12.63 | 0 | 1.00 / — | 0.06 / — |
| **ValueList** | 25193.19 | 418.76 | 0 | 16.45 / — | 1.00 / — |
| Badeend | 1769.12 | 22.43 | 0 | 1.16 / — | 0.07 / — |
| Trees | 43248.15 | 2621.61 | 0 | 28.24 / — | 1.72 / — |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 172.04 | 28.56 | 0 | 0.99 / — | <0.01 / — |
| BCL ImmutableList | 278706.46 | 6758.16 | 0 | 1610.11 / — | 4.00 / — |
| **ValueArray** | 173.10 | 13.49 | 0 | 1.00 / — | <0.01 / — |
| **ValueList** | 69595.06 | 4876.39 | 0 | 402.06 / — | 1.00 / — |
| Badeend | 172.50 | 3.41 | 0 | 1.00 / — | <0.01 / — |
| Trees | 494979.86 | 28985.50 | 0 | 2859.54 / — | 7.11 / — |

**Indexed access (per access)**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 0.51 | 0.01 | 0 | 0.96 / — | 0.06 / — |
| BCL ImmutableList | 8.12 | 0.25 | 0 | 15.41 / — | 1.03 / — |
| **ValueArray** | 0.53 | 0.02 | 0 | 1.00 / — | 0.07 / — |
| **ValueList** | 7.90 | 0.19 | 0 | 14.99 / — | 1.00 / — |
| Badeend | 0.74 | 0.03 | 0 | 1.40 / — | 0.09 / — |
| Trees | 51.00 | 0.34 | 0 | 96.75 / — | 6.45 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 695.47 | 163.52 | 16408 | 0.88 / 1.00 | 28.13 / 146.50 |
| BCL ImmutableList | 17.48 | 6.34 | 72 | 0.02 / <0.01 | 0.71 / 0.64 |
| **ValueArray** | 786.16 | 211.50 | 16448 | 1.00 / 1.00 | 31.80 / 146.86 |
| **ValueList** | 24.72 | 7.43 | 112 | 0.03 / 0.01 | 1.00 / 1.00 |
| Badeend | 776.93 | 152.16 | 16456 | 0.99 / 1.00 | 31.43 / 146.93 |
| Trees | 521.05 | 36.58 | 464 | 0.66 / 0.03 | 21.08 / 4.14 |

### Sets

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 2707.15 | 511.25 | 5704 | 0.96 / 0.99 | 0.43 / 0.04 |
| BCL FrozenSet | 52832.62 | 27888.53 | 175304 | 18.73 / 30.31 | 8.35 / 1.12 |
| **ValueSet** | 2821.18 | 229.64 | 5784 | 1.00 / 1.00 | 0.45 / 0.04 |
| **ValueHashSet** | 6330.67 | 4601.73 | 155880 | 2.24 / 26.95 | 1.00 / 1.00 |
| Badeend | 13712.00 | 2359.92 | 77896 | 4.86 / 13.47 | 2.17 / 0.50 |
| Trees | 11853.59 | 123.57 | 4776 | 4.20 / 0.83 | 1.87 / 0.03 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 728933.77 | 39480.76 | 229456 | 0.99 / 1.00 | 46.19 / 2.94 |
| BCL FrozenSet | 48061.40 | 7198.92 | 175208 | 0.07 / 0.76 | 3.05 / 2.25 |
| **ValueSet** | 736175.37 | 32941.08 | 229488 | 1.00 / 1.00 | 46.64 / 2.94 |
| **ValueHashSet** | 15782.54 | 3284.25 | 77936 | 0.02 / 0.34 | 1.00 / 1.00 |
| Badeend | 12451.66 | 7726.52 | 77896 | 0.02 / 0.34 | 0.79 / 1.00 |
| Trees | 2848361.29 | 143956.77 | 344240 | 3.87 / 1.50 | 180.48 / 4.42 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 50418.14 | 667.41 | 0 | 0.97 / — | 18.33 / — |
| BCL FrozenSet | 1428.89 | 47.11 | 0 | 0.03 / — | 0.52 / — |
| **ValueSet** | 51901.31 | 1199.52 | 0 | 1.00 / — | 18.87 / — |
| **ValueHashSet** | 2750.92 | 165.30 | 0 | 0.05 / — | 1.00 / — |
| Badeend | 2920.92 | 49.10 | 0 | 0.06 / — | 1.06 / — |
| Trees | 67259.97 | 3627.02 | 0 | 1.30 / — | 24.45 / — |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 780664.35 | 68705.16 | 78040 | 1.05 / — | 65.30 / — |
| BCL FrozenSet | 6314.59 | 124.35 | 0 | 0.01 / — | 0.53 / — |
| **ValueSet** | 741980.16 | 7825.93 | 0 | 1.00 / — | 62.07 / — |
| **ValueHashSet** | 11954.20 | 809.58 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 9144.32 | 255.34 | 0 | 0.01 / — | 0.76 / — |
| Trees | 1432624.58 | 51571.89 | 131752 | 1.93 / — | 119.84 / — |

**Membership lookup (50% hits)**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 8.80 | 0.58 | 0 | 0.71 / — | 3.67 / — |
| BCL FrozenSet | 1.73 | 0.04 | 0 | 0.14 / — | 0.72 / — |
| **ValueSet** | 12.34 | 0.43 | 0 | 1.00 / — | 5.15 / — |
| **ValueHashSet** | 2.40 | 0.09 | 0 | 0.19 / — | 1.00 / — |
| Badeend | 1.71 | 0.13 | 0 | 0.14 / — | 0.71 / — |
| Trees | 277.88 | 23.21 | 136 | 22.53 / — | 115.94 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 250.01 | 14.93 | 832 | 0.99 / 0.96 | 0.07 / 0.01 |
| BCL FrozenSet | 57897.03 | 1147.92 | 175248 | 228.37 / 202.83 | 17.06 / 2.25 |
| **ValueSet** | 253.52 | 35.95 | 864 | 1.00 / 1.00 | 0.07 / 0.01 |
| **ValueHashSet** | 3394.43 | 338.38 | 77936 | 13.39 / 90.20 | 1.00 / 1.00 |
| Badeend | 15218.71 | 6387.20 | 77896 | 60.03 / 90.16 | 4.48 / 1.00 |
| Trees | 899.58 | 56.62 | 824 | 3.55 / 0.95 | 0.27 / 0.01 |

### Dictionaries

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1345.11 | 112.08 | 3176 | 0.89 / 0.96 | 0.06 / 0.02 |
| BCL FrozenDictionary | 67506.43 | 29731.43 | 243904 | 44.79 / 73.47 | 3.11 / 1.25 |
| **ValueDictionary** | 1507.34 | 234.03 | 3320 | 1.00 / 1.00 | 0.07 / 0.02 |
| **ValueHashDictionary** | 21705.27 | 4187.71 | 194833 | 14.40 / 58.68 | 1.00 / 1.00 |
| Badeend (reusable) | 34514.01 | 37167.29 | 194672 | 22.90 / 58.64 | 1.59 / 1.00 |
| ImTools | 1874.57 | 132.32 | 5080 | 1.24 / 1.53 | 0.09 / 0.03 |
| Trees | 23928.40 | 915.31 | 11552 | 15.87 / 3.48 | 1.10 / 0.06 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 761485.88 | 60320.57 | 229448 | 1.00 / 1.00 | 27.41 / 2.36 |
| BCL FrozenDictionary | 135618.97 | 8162.42 | 469186 | 0.18 / 2.04 | 4.88 / 4.82 |
| **ValueDictionary** | 764552.77 | 27786.16 | 229480 | 1.00 / 1.00 | 27.52 / 2.36 |
| **ValueHashDictionary** | 27781.49 | 15387.73 | 97400 | 0.04 / 0.42 | 1.00 / 1.00 |
| Badeend | 17588.33 | 16301.90 | 97336 | 0.02 / 0.42 | 0.63 / 1.00 |
| ImTools | 955609.49 | 64391.75 | 1359120 | 1.25 / 5.92 | 34.40 / 13.95 |
| Trees | 2839862.24 | 90563.95 | 390232 | 3.71 / 1.70 | 102.22 / 4.01 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 58487.98 | 1004.91 | 0 | 1.01 / — | 20.37 / — |
| BCL FrozenDictionary | 3208.13 | 52.89 | 0 | 0.06 / — | 1.12 / — |
| **ValueDictionary** | 58052.94 | 957.78 | 0 | 1.00 / — | 20.22 / — |
| **ValueHashDictionary** | 2871.67 | 77.71 | 0 | 0.05 / — | 1.00 / — |
| Badeend | 3245.96 | 173.45 | 0 | 0.06 / — | 1.13 / — |
| ImTools | 46787.48 | 282.83 | 176 | 0.81 / — | 16.29 / — |
| Trees | 63727.87 | 611.58 | 0 | 1.10 / — | 22.19 / — |

**Key lookup (50% hits)**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 8.42 | 0.71 | 0 | 0.95 / — | 3.73 / — |
| BCL FrozenDictionary | 2.06 | 0.29 | 0 | 0.23 / — | 0.91 / — |
| **ValueDictionary** | 8.88 | 0.09 | 0 | 1.00 / — | 3.94 / — |
| **ValueHashDictionary** | 2.25 | 0.85 | 0 | 0.25 / — | 1.00 / — |
| Badeend | 2.91 | 0.03 | 0 | 0.33 / — | 1.29 / — |
| ImTools | 16.03 | 1.02 | 0 | 1.80 / — | 7.11 / — |
| Trees | 275.95 | 3.52 | 136 | 31.07 / — | 122.37 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 132.94 | 13.62 | 432 | 0.97 / 0.93 | 0.01 / <0.01 |
| BCL FrozenDictionary | 63516.81 | 1180.22 | 243904 | 465.07 / 525.66 | 6.20 / 2.50 |
| **ValueDictionary** | 136.57 | 27.74 | 464 | 1.00 / 1.00 | 0.01 / <0.01 |
| **ValueHashDictionary** | 10239.95 | 1499.82 | 97400 | 74.98 / 209.91 | 1.00 / 1.00 |
| Badeend | 15679.90 | 4122.41 | 97336 | 114.81 / 209.78 | 1.53 / 1.00 |
| ImTools | 58.10 | 3.93 | 200 | 0.43 / 0.43 | 0.01 / <0.01 |
| Trees | 2062.77 | 56.74 | 1824 | 15.10 / 3.93 | 0.20 / 0.02 |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 222160.92 | 2458.22 | 0 | 0.84 / — | 19.60 / — |
| BCL FrozenDictionary | 9093.82 | 1211.77 | 0 | 0.03 / — | 0.80 / — |
| **ValueDictionary** | 264779.92 | 3480.88 | 0 | 1.00 / — | 23.36 / — |
| **ValueHashDictionary** | 11335.79 | 167.20 | 0 | 0.04 / — | 1.00 / — |
| Badeend | 11090.68 | 243.00 | 0 | 0.04 / — | 0.98 / — |
| ImTools | 280954.69 | 2178.11 | 176 | 1.06 / — | 24.78 / — |
| Trees | 1464517.28 | 50037.58 | 557056 | 5.53 / — | 129.19 / — |

<!-- competitive:end -->

## Ownership transfer

Includes source construction. Transfer-only allocations at N32 and N4096 are 40 B for Array, 104 B for HashSet and 128 B for Dictionary. Source construction still costs time.

| Type | Copy mean ± Error (µs) | Move mean ± Error (µs) | Copy (allocated) | Move (allocated) |
|---|---:|---:|---:|---:|
| Array | 1.293 ± 2.047 | 0.658 ± 0.890 | 32.09 KiB | 16.06 KiB |
| HashSet | 18.890 ± 5.712 | 16.151 ± 1.104 | 152.18 KiB | 76.17 KiB |
| Dictionary | 45.943 ± 2.578 | 17.517 ± 1.654 | 190.23 KiB | 95.20 KiB |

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

[Raw retained-memory samples](../benchmark-retained-50014248800.json).

## Focused comparisons (same publication run)

Frozen compares a reproduction of the old path; SortedArray/Ordered compare constructor reconstruction, not the previous binary.

| Operation | Reference mean ± Error (µs) | Optimized mean ± Error (µs) | Reference / optimized allocation |
|---|---:|---:|---|
| Hash dictionary interface / native equality | 12.641 ± 0.260 | 11.336 ± 0.167 | 0 / 0 B |
| Frozen dictionary replacement | 286.633 ± 29.841 | 62.616 ± 10.215 | 986892 / 243912 B |
| Sorted array dictionary Build | 253.268 ± 19.240 | 101.980 ± 7.359 | 452978 / 110760 B |
| Ordered dictionary Build | 43.362 ± 15.991 | 11.721 ± 0.442 | 130264 / 130264 B |

Ordered direct construction is 40.356 µs versus BCL 21.211 µs (errors 4.868 and 3.189 µs). The array equality profile compares both default and modulo-17 policies at 32 and 4096 entries, equal and last-different inputs: mean ValueArray/BCL ratios 0.84–1.21, all zero allocation. [Array profile](https://github.com/Immutive/ValueCollections/actions/runs/50014248800/job/154171358364).

## Builder comparison with matched output contracts

4096 dictionary entries, 16 existing-value replacements, including builder creation and final snapshot. Same-run ShortRun means. Ratios normalize to ValueHashDictionary separately for each output contract.

| Implementation / operation | µs | Error (µs) | B/op | Time ratio | Allocation ratio |
|---|---:|---:|---:|---:|---:|
| ValueHashDictionary MoveToImmutable | 10.769 | 3.432 | 97560 | 1.00 | 1.00 |
| Badeend Build | 18.273 | 7.609 | 97336 | 1.70 | 1.00 |
| ValueHashDictionary Build | 21.705 | 4.188 | 194833 | 1.00 | 1.00 |
| Badeend ToValueDictionary | 34.514 | 37.167 | 194672 | 1.59 | 1.00 |

Persistent ValueDictionary Build: 1.507 µs (3320 B/op); MoveToImmutable: 1.467 µs (3320 B/op). Account for measurement uncertainty when interpreting mean rankings. MoveToImmutable resets the builder, whereas Badeend Build ends editing. [Measurement log](https://github.com/Immutive/ValueCollections/actions/runs/50014248800/job/154171358228)

## Ordered and sorted equality fast paths

Two independent equal 4096-entry collections of integers, same ordering and equality policies. ShortRun on one hosted runner. Shared means the public ValueEquality lookup/enumeration path; Native means direct positional or sorted-order traversal. Different ordering identities and cross-representation comparisons retain the shared path.

| Type | Shared mean ± Error (µs) | Native mean ± Error (µs) | Shared / Native allocation |
|---|---:|---:|---:|
| Ordered dictionary | 16.109 ± 0.372 | 7.678 ± 0.379 | 0 / 0 B |
| Sorted array dictionary | 69.987 ± 6.914 | 20.816 ± 0.625 | 0 / 0 B |
| Sorted set | 84.867 ± 39.382 | 91.322 ± 10.933 | 64 / 0 B |
| Sorted tree dictionary | 312.955 ± 49.541 | 54.187 ± 3.926 | 56 / 0 B |

Error is BenchmarkDotNet's reported interval half-width, not standard deviation. The sorted-set native mean was higher in this run, but allocated less. The measurements are not a precise speedup guarantee. [Measurement](https://github.com/Immutive/ValueCollections/actions/runs/50014248800/job/154171358236). An earlier same-run ordered comparison was 20.244 vs 9.810 µs, neither allocated ([log](https://github.com/Immutive/ValueCollections/actions/runs/49792986740/job/153405222989)).

## Frozen equality — current measurements

| Type | Shared (µs) | Native (µs) | Shared / Native time | Shared / Native allocation |
|---|---:|---:|---:|---:|
| FrozenSet | 8.795 | 6.495 | 1.35 | 32 / 0 B |
| FrozenDictionary | 12.913 | 11.190 | 1.15 | 40 / 0 B |

[Set](https://github.com/Immutive/ValueCollections/actions/runs/50014248800/job/154171358204) · [Dictionary](https://github.com/Immutive/ValueCollections/actions/runs/50014248800/job/154171358228)

## Analysis snapshot workload

Case-insensitive string keys and peak records; size and edit count are varied. String hash randomization can change persistent-tree shapes and allocation counts between processes. Each operation produces the resulting snapshot. Compare only within the same size/edit count. Retained samples exclude prebuilt keys and peak records.

| Size | Updates | Method | Mean (µs) | Error (µs) | B/op |
| ---: | ---: | --- | ---: | ---: | ---: |
| 128 | 1 | BclPersistent | 0.089 | 0.004 | 168 |
| 128 | 1 | ValuePersistent | 0.080 | 0.003 | 136 |
| 128 | 1 | ValueHash | 1.079 | 0.267 | 3848 |
| 128 | 1 | PersistentBuilder | 0.183 | 0.008 | 440 |
| 128 | 1 | HashBuilder | 2.212 | 0.197 | 7728 |
| 128 | 16 | BclPersistent | 2.613 | 0.228 | 5248 |
| 128 | 16 | ValuePersistent | 2.970 | 0.342 | 6464 |
| 128 | 16 | ValueHash | 16.079 | 13.672 | 61568 |
| 128 | 16 | PersistentBuilder | 1.792 | 0.123 | 2488 |
| 128 | 16 | HashBuilder | 2.375 | 0.584 | 7728 |
| 4096 | 1 | BclPersistent | 0.122 | 0.012 | 232 |
| 4096 | 1 | ValuePersistent | 0.129 | 0.019 | 264 |
| 4096 | 1 | ValueHash | 64.925 | 2.164 | 136300 |
| 4096 | 1 | PersistentBuilder | 0.304 | 0.034 | 760 |
| 4096 | 1 | HashBuilder | 120.652 | 1.613 | 272664 |
| 4096 | 16 | BclPersistent | 3.377 | 0.122 | 7104 |
| 4096 | 16 | ValuePersistent | 3.243 | 0.097 | 6976 |
| 4096 | 16 | ValueHash | 864.007 | 48.444 | 2180807 |
| 4096 | 16 | PersistentBuilder | 2.252 | 0.155 | 3192 |
| 4096 | 16 | HashBuilder | 108.287 | 4.959 | 272664 |

| Storage | Latest only (B) | All 65 (B) |
| --- | ---: | ---: |
| persistent | 262280 | 295760 |
| hash | 136320 | 8858352 |

[Analysis profile](https://github.com/Immutive/ValueCollections/actions/runs/50014248800/job/154171358261)

## Reproduction and sources

Check out the measured commit and use the profiles and filters in the benchmark guide. Record measurements of current code as a separate run. Hosted runner measurements are not performance guarantees.

- [142-case measurement](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7753030395)
- [#34](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7763990655), [#35](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764321462), [#36](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764530292), [#37](https://github.com/Immutive/ValueCollections/issues/37), [#38](https://github.com/Immutive/ValueCollections/issues/38)
- [Benchmark guide](https://github.com/Immutive/ValueCollections/blob/main/benchmarks/README.md)
