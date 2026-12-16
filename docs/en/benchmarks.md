# Benchmarks and competitive comparison

[日本語](../ja/benchmarks.md) · [Complexity](complexity.md) · [All 142 cases (CSV)](../benchmark-results-49669180104.csv)

## Measurement conditions

Development measurements on 2026-12-16, run 49669180104, head 7985a433, .NET 10.0.16, SDK 10.0.405, BenchmarkDotNet 0.15.8, Linux x64. Competitors: BCL, Badeend.ValueCollections 0.3.2, ImTools.dll 4.0.0, TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74. ShortRun: one launch, three warmups and three measurements. Error is the 99.9% confidence interval half-width. CPUs are recorded in the CSV. Workload: 4096 int entries, seed 42; lookup normalized per operation from 64 operations (50% hits for dictionaries and sets). Batches include 16 edits and final snapshot creation. Equality compares independently constructed equal contents, not BCL reference equality. Do not calculate speedups across CPUs. These are pre-RC development measurements, not a complete rerun of the released RC.

## Choosing storage

Consider persistent storage for frequent edits and retained histories, hash/frozen storage for read-heavy workloads, and arrays for contiguous sequences. ValueArray equality is close to BCL Span, while Badeend has a lower mean in this run. Competitors win some operations; no universal superiority is claimed. Reusable Build differs from terminal competitor Build. External UnsafeMoveFrom requires exclusive ownership.

## Competitive comparison by operation (114 cases)

For each operation, normalize separately to the two ValueCollections storage implementations (1.00). Ratios are candidate / reference; lower is better. Each ratio cell is time ratio / allocation ratio. A zero allocation denominator is shown as —; compare measured B/op instead. Time is ns/op, and Error is the 99.9% confidence interval half-width. Bold rows identify references. Do not compare ratios across operations or CPUs.

### Sequences

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 875.56 | 38.31 | 16440 | 0.46 / 0.50 | 0.88 / 13.01 |
| BCL ImmutableList | 930.45 | 65.80 | 1176 | 0.49 / 0.04 | 0.93 / 0.93 |
| **ValueArray** | 1910.72 | 1526.16 | 32888 | 1.00 / 1.00 | 1.91 / 26.02 |
| **ValueList** | 1000.02 | 78.35 | 1264 | 0.52 / 0.04 | 1.00 / 1.00 |
| Badeend | 922.22 | 218.67 | 16456 | 0.48 / 0.50 | 0.92 / 13.02 |
| Trees | 1849.47 | 146.47 | 520 | 0.97 / 0.02 | 1.85 / 0.41 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 796.73 | 141.74 | 16408 | 0.90 / 1.00 | 0.02 / 0.08 |
| BCL ImmutableList | 54005.16 | 19102.56 | 196632 | 61.27 / 11.95 | 1.03 / 1.00 |
| **ValueArray** | 881.38 | 272.03 | 16448 | 1.00 / 1.00 | 0.02 / 0.08 |
| **ValueList** | 52640.62 | 4468.35 | 196672 | 59.73 / 11.96 | 1.00 / 1.00 |
| Badeend | 868.93 | 61.26 | 16456 | 0.99 / 1.00 | 0.02 / 0.08 |
| Trees | 116214.58 | 17666.00 | 45776 | 131.86 / 2.78 | 2.21 / 0.23 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1909.24 | 129.77 | 0 | 1.00 / — | 0.06 / — |
| BCL ImmutableList | 30227.79 | 1292.68 | 0 | 15.81 / — | 0.99 / — |
| **ValueArray** | 1911.57 | 19.32 | 0 | 1.00 / — | 0.06 / — |
| **ValueList** | 30524.97 | 199.50 | 0 | 15.97 / — | 1.00 / — |
| Badeend | 2218.92 | 129.07 | 0 | 1.16 / — | 0.07 / — |
| Trees | 54195.09 | 3141.55 | 0 | 28.35 / — | 1.78 / — |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 219.67 | 15.03 | 0 | 0.99 / — | 0.00 / — |
| BCL ImmutableList | 349342.81 | 172498.66 | 0 | 1566.87 / — | 3.94 / — |
| **ValueArray** | 222.96 | 8.17 | 0 | 1.00 / — | 0.00 / — |
| **ValueList** | 88559.39 | 3316.53 | 0 | 397.21 / — | 1.00 / — |
| Badeend | 196.11 | 14.97 | 0 | 0.88 / — | 0.00 / — |
| Trees | 757107.64 | 123501.42 | 0 | 3395.78 / — | 8.55 / — |

**Indexed access (per access)**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 0.39 | 0.03 | 0 | 0.77 / — | 0.04 / — |
| BCL ImmutableList | 9.62 | 1.41 | 0 | 19.15 / — | 0.88 / — |
| **ValueArray** | 0.50 | 0.06 | 0 | 1.00 / — | 0.05 / — |
| **ValueList** | 10.90 | 0.42 | 0 | 21.70 / — | 1.00 / — |
| Badeend | 0.70 | 0.05 | 0 | 1.39 / — | 0.06 / — |
| Trees | 70.82 | 3.99 | 0 | 140.98 / — | 6.50 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 801.59 | 57.01 | 16408 | 0.92 / 1.00 | 22.12 / 146.50 |
| BCL ImmutableList | 25.55 | 4.14 | 72 | 0.03 / 0.00 | 0.70 / 0.64 |
| **ValueArray** | 871.12 | 232.78 | 16448 | 1.00 / 1.00 | 24.04 / 146.86 |
| **ValueList** | 36.24 | 3.02 | 112 | 0.04 / 0.01 | 1.00 / 1.00 |
| Badeend | 903.55 | 84.39 | 16456 | 1.04 / 1.00 | 24.93 / 146.93 |
| Trees | 713.50 | 22.04 | 464 | 0.82 / 0.03 | 19.69 / 4.14 |

### Sets

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 3458.24 | 16.00 | 5704 | 0.96 / 0.99 | 0.27 / 0.04 |
| BCL FrozenSet | 70093.90 | 354.67 | 175304 | 19.48 / 30.31 | 5.43 / 1.12 |
| **ValueSet** | 3597.73 | 15.63 | 5784 | 1.00 / 1.00 | 0.28 / 0.04 |
| **ValueHashSet** | 12919.93 | 6516.81 | 155880 | 3.59 / 26.95 | 1.00 / 1.00 |
| Badeend | 21098.00 | 2291.03 | 77896 | 5.86 / 13.47 | 1.63 / 0.50 |
| Trees | 16042.09 | 428.77 | 4776 | 4.46 / 0.83 | 1.24 / 0.03 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 955691.85 | 104075.96 | 229456 | 0.97 / 1.00 | 43.76 / 2.94 |
| BCL FrozenSet | 67019.89 | 5399.71 | 175208 | 0.07 / 0.76 | 3.07 / 2.25 |
| **ValueSet** | 980222.55 | 213725.94 | 229488 | 1.00 / 1.00 | 44.88 / 2.94 |
| **ValueHashSet** | 21841.41 | 602.25 | 77936 | 0.02 / 0.34 | 1.00 / 1.00 |
| Badeend | 17704.48 | 1455.87 | 77896 | 0.02 / 0.34 | 0.81 / 1.00 |
| Trees | 3974706.18 | 333814.94 | 344240 | 4.05 / 1.50 | 181.98 / 4.42 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 69317.07 | 1365.94 | 0 | 1.02 / — | 19.67 / — |
| BCL FrozenSet | 1849.31 | 38.88 | 0 | 0.03 / — | 0.52 / — |
| **ValueSet** | 67735.94 | 2521.33 | 0 | 1.00 / — | 19.22 / — |
| **ValueHashSet** | 3524.00 | 63.07 | 0 | 0.05 / — | 1.00 / — |
| Badeend | 3745.83 | 110.55 | 0 | 0.06 / — | 1.06 / — |
| Trees | 90141.78 | 29634.07 | 0 | 1.33 / — | 25.58 / — |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 997956.51 | 27972.77 | 78040 | 1.02 / — | 65.27 / — |
| BCL FrozenSet | 8472.46 | 434.98 | 0 | 0.01 / — | 0.55 / — |
| **ValueSet** | 982884.99 | 67979.28 | 0 | 1.00 / — | 64.29 / — |
| **ValueHashSet** | 15289.38 | 1112.08 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 11017.58 | 1732.95 | 0 | 0.01 / — | 0.72 / — |
| Trees | 1956522.00 | 107674.80 | 131752 | 1.99 / — | 127.97 / — |

**Membership lookup (50% hits)**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 12.79 | 0.25 | 0 | 0.73 / — | 5.15 / — |
| BCL FrozenSet | 2.15 | 0.17 | 0 | 0.12 / — | 0.86 / — |
| **ValueSet** | 17.51 | 1.59 | 0 | 1.00 / — | 7.05 / — |
| **ValueHashSet** | 2.48 | 0.09 | 0 | 0.14 / — | 1.00 / — |
| Badeend | 2.07 | 0.04 | 0 | 0.12 / — | 0.83 / — |
| Trees | 376.10 | 27.34 | 136 | 21.48 / — | 151.53 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 317.43 | 2.72 | 832 | 0.97 / 0.96 | 0.05 / 0.01 |
| BCL FrozenSet | 70805.15 | 5361.98 | 175248 | 216.95 / 202.83 | 11.21 / 2.25 |
| **ValueSet** | 326.36 | 6.89 | 864 | 1.00 / 1.00 | 0.05 / 0.01 |
| **ValueHashSet** | 6315.51 | 1458.33 | 77936 | 19.35 / 90.20 | 1.00 / 1.00 |
| Badeend | 20945.91 | 427.22 | 77896 | 64.18 / 90.16 | 3.32 / 1.00 |
| Trees | 1268.72 | 5.49 | 824 | 3.89 / 0.95 | 0.20 / 0.01 |

### Dictionaries

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1390.02 | 227.03 | 3176 | 0.98 / 0.96 | 0.07 / 0.02 |
| BCL FrozenDictionary | 66931.50 | 23520.71 | 243904 | 46.98 / 73.47 | 3.22 / 1.25 |
| **ValueDictionary** | 1424.60 | 188.24 | 3320 | 1.00 / 1.00 | 0.07 / 0.02 |
| **ValueHashDictionary** | 20793.85 | 1068.30 | 194833 | 14.60 / 58.68 | 1.00 / 1.00 |
| Badeend | 15934.02 | 2675.26 | 97336 | 11.18 / 29.32 | 0.77 / 0.50 |
| ImTools | 1735.18 | 537.42 | 5080 | 1.22 / 1.53 | 0.08 / 0.03 |
| Trees | 23604.36 | 1012.59 | 11552 | 16.57 / 3.48 | 1.14 / 0.06 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 767225.80 | 30812.08 | 229448 | 1.02 / 1.00 | 22.26 / 2.35 |
| BCL FrozenDictionary | 130923.58 | 7452.21 | 469186 | 0.17 / 2.04 | 3.80 / 4.82 |
| **ValueDictionary** | 753224.64 | 51988.50 | 229480 | 1.00 / 1.00 | 21.86 / 2.36 |
| **ValueHashDictionary** | 34459.96 | 6405.19 | 97432 | 0.05 / 0.42 | 1.00 / 1.00 |
| Badeend | 16234.44 | 7576.01 | 97336 | 0.02 / 0.42 | 0.47 / 1.00 |
| ImTools | 935429.47 | 50592.72 | 1359120 | 1.24 / 5.92 | 27.15 / 13.95 |
| Trees | 2981125.50 | 160065.43 | 390232 | 3.96 / 1.70 | 86.51 / 4.01 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 56776.99 | 1858.43 | 0 | 0.97 / — | 19.86 / — |
| BCL FrozenDictionary | 3212.82 | 58.70 | 0 | 0.06 / — | 1.12 / — |
| **ValueDictionary** | 58267.52 | 2766.60 | 0 | 1.00 / — | 20.39 / — |
| **ValueHashDictionary** | 2858.32 | 79.20 | 0 | 0.05 / — | 1.00 / — |
| Badeend | 3249.99 | 43.90 | 0 | 0.06 / — | 1.14 / — |
| ImTools | 45339.86 | 3277.75 | 176 | 0.78 / — | 15.86 / — |
| Trees | 63864.93 | 2030.24 | 0 | 1.10 / — | 22.34 / — |

**Key lookup (50% hits)**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 8.16 | 0.26 | 0 | 0.91 / — | 3.59 / — |
| BCL FrozenDictionary | 2.03 | 0.09 | 0 | 0.23 / — | 0.89 / — |
| **ValueDictionary** | 8.95 | 0.13 | 0 | 1.00 / — | 3.94 / — |
| **ValueHashDictionary** | 2.27 | 0.06 | 0 | 0.25 / — | 1.00 / — |
| Badeend | 2.92 | 0.21 | 0 | 0.33 / — | 1.29 / — |
| ImTools | 15.74 | 0.31 | 0 | 1.76 / — | 6.93 / — |
| Trees | 259.66 | 4.28 | 136 | 29.00 / — | 114.24 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 143.02 | 10.07 | 432 | 1.00 / 0.93 | 0.01 / 0.00 |
| BCL FrozenDictionary | 68710.47 | 7287.74 | 243904 | 479.20 / 525.66 | 6.48 / 2.50 |
| **ValueDictionary** | 143.38 | 8.70 | 464 | 1.00 / 1.00 | 0.01 / 0.00 |
| **ValueHashDictionary** | 10607.41 | 4763.19 | 97400 | 73.98 / 209.91 | 1.00 / 1.00 |
| Badeend | 17545.87 | 3225.52 | 97336 | 122.37 / 209.78 | 1.65 / 1.00 |
| ImTools | 59.17 | 9.98 | 200 | 0.41 / 0.43 | 0.01 / 0.00 |
| Trees | 2102.65 | 85.82 | 1824 | 14.66 / 3.93 | 0.20 / 0.02 |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 238493.91 | 5529.06 | 0 | 1.01 / — | 18.91 / — |
| BCL FrozenDictionary | 9110.67 | 280.66 | 0 | 0.04 / — | 0.72 / — |
| **ValueDictionary** | 235694.40 | 16042.28 | 0 | 1.00 / — | 18.69 / — |
| **ValueHashDictionary** | 12612.16 | 190.44 | 0 | 0.05 / — | 1.00 / — |
| Badeend | 11769.18 | 384.42 | 0 | 0.05 / — | 0.93 / — |
| ImTools | 281401.50 | 2678.67 | 176 | 1.19 / — | 22.31 / — |
| Trees | 1407006.76 | 57491.34 | 557056 | 5.97 / — | 111.56 / — |

## Ownership transfer

Includes source construction. Transfer-only allocations at N32 and N4096 are 40 B for Array, 104 B for HashSet and 128 B for Dictionary. Source construction still costs time.

| Type | Copy (µs) | Move (µs) | Copy (B/op) | Move (B/op) |
|---|---:|---:|---:|---:|
| Array | 1.464 | 0.725 | 32856 | 16448 |
| HashSet | 25.657 | 24.912 | 155832 | 78000 |
| Dictionary | 64.034 | 22.043 | 194800 | 97480 |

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

## Subsequent focused measurements

Comparisons within each run. Frozen uses a reproduction of the old path; SortedArray and Ordered compare constructor reconstruction, not the previous binary.

| Operation | Reference (µs) | Optimized (µs) | Reference / optimized allocation |
|---|---:|---:|---|
| Hash dictionary equality (#34) | 12.503 | 11.383 | 0 / 0 B |
| Frozen dictionary replacement (#35) | 332.30 | 67.10 | 986892 / 243912 B |
| Sorted array dictionary Build (#37) | 208.28 | 92.78 | 442.36 / 108.16 KB (reported) |
| Ordered dictionary Build (#38) | 41.46 | 12.65 | 127.21 / 127.21 KB (reported) |

In #36 persistent dictionary equality was 239.089 µs for ValueDictionary, 240.993 µs for generic BCL content comparison and 229.800 µs for int-specific BCL comparison. Ordered retains 8,463,024 B for 65 snapshots versus BCL 6,324,760 B. Direct construction is 42.03 µs versus BCL 23.38 µs. Simplicity and compatibility were prioritized.

## Builder comparison with matched output contracts

4096 dictionary entries, 16 existing-value replacements, including builder creation and final snapshot. Same-run ShortRun means. Ratios normalize to ValueHashDictionary separately for each output contract.

| Implementation / operation | µs | Error (µs) | B/op | Time ratio | Allocation ratio |
|---|---:|---:|---:|---:|---:|
| ValueHashDictionary MoveToImmutable | 11.684 | 5.839 | 97562 | 1.00 | 1.00 |
| Badeend Build | 16.074 | 6.462 | 97336 | 1.38 | 1.00 |
| ValueHashDictionary Build | 24.028 | 8.322 | 194837 | 1.00 | 1.00 |
| Badeend ToValueDictionary | 27.610 | 1.867 | 194672 | 1.15 | 1.00 |

Persistent ValueDictionary Build: 1.711 µs; MoveToImmutable: 1.676 µs; both 3320 B/op. Account for measurement uncertainty when interpreting mean rankings. MoveToImmutable resets the builder, whereas Badeend Build ends editing. [Measurement log](https://github.com/Immutive/ValueCollections/actions/runs/49780860243/job/153363628038)

## Ordered and sorted equality fast paths

Two independent equal 4096-entry collections of integers, same ordering and equality policies. ShortRun on one hosted runner. Shared means the public ValueEquality lookup/enumeration path; Native means direct positional or sorted-order traversal. Different ordering identities and cross-representation comparisons retain the shared path.

| Type | Shared mean ± Error (µs) | Native mean ± Error (µs) | Shared / Native allocation |
|---|---:|---:|---:|
| Ordered dictionary | 10.682 ± 0.9402 | 4.874 ± 0.2814 | 0 / 0 B |
| Sorted array dictionary | 126.10 ± 69.916 | 13.08 ± 1.378 | 0 / 0 B |
| Sorted set | 144.57 ± 92.215 | 64.20 ± 4.755 | 64 / 0 B |
| Sorted tree dictionary | 298.86 ± 115.63 | 49.15 ± 16.82 | 56 / 0 B |

Error is BenchmarkDotNet's reported interval half-width, not standard deviation. The sorted shared paths have wide intervals; the measurements support the algorithmic improvement, not a precise speedup guarantee. [Measurement](https://github.com/Immutive/ValueCollections/actions/runs/49794972038/job/153412195266). An earlier same-run ordered comparison was 20.244 vs 9.810 µs, neither allocated ([log](https://github.com/Immutive/ValueCollections/actions/runs/49792986740/job/153405222989)).

## Reproduction and sources

Check out the measured commit and use the profiles and filters in the benchmark guide. Record measurements of current code as a separate run. Hosted runner measurements are not performance guarantees.

- [142-case measurement](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7753030395)
- [#34](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7763990655), [#35](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764321462), [#36](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764530292), [#37](https://github.com/Immutive/ValueCollections/issues/37), [#38](https://github.com/Immutive/ValueCollections/issues/38)
- [Benchmark guide](https://github.com/Immutive/ValueCollections/blob/main/benchmarks/README.md)
