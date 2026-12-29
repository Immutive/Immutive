# Benchmarks and competitive comparison

[日本語](../ja/benchmarks.md) · [Complexity](complexity.md) · [Historical 142 cases (CSV)](../benchmark-results-49669180104.csv)

[Comparison CSV](../benchmark-results-27fd8eb-competitive.csv) · [27fd8eb](https://github.com/Immutive/Immutive/tree/27fd8eb4a6cef21af92fc280d1e9c7e83dfdd5a3543d2f43b82fa0edf40e5fca/products/ValueCollections)

## Measurement conditions

Measured on 2026-12-29 on shared Linux x64, Intel Xeon Platinum 8573C, SDK 10.0.405, .NET 10.0.16 and BenchmarkDotNet 0.15.8. Sequences use the integers 0 through 4,095 in ascending order. Sets and dictionaries use the same 4,096 integer keys shuffled with seed 42. Lookup times are per operation over batches of 64, with 50% hits for sets and dictionaries. Batch includes 16 edits and the final snapshot. Equality compares distinct values with equal contents. Competitors include the BCL, Badeend.ValueCollections 0.3.2, ImTools.dll 4.0.0 and TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74.

We ran the three comparisons sequentially on CPU 3, using one launch, three warmups and three measurements per case. The CSV contains the 114 tabulated cases and 11 variants with different implementations or output contracts. In 99 of 125 cases, the 99.9% confidence interval half-width exceeded the mean. These short runs on a shared host do not establish a speed ranking.

The [order example](https://github.com/Immutive/Immutive/blob/c1f56f66eff3ea0b92ea96b8fa78eadda20a4b67aa48e443778a4a902952bf4a/examples/BusinessDataManagement/equivalent/README.md) measures the change to ValueLookup separately, including the cost of the first append. The tables below cover sequences, sets and dictionaries. [Previous comparison](../benchmark-results-bf5b819-competitive.csv) · [Previous retention samples](../benchmark-retained-bf5b819.json)

```sh
DOTNET_PROCESSOR_COUNT=1 taskset -c 3 python3 -B benchmarks/run.py smoke
DOTNET_PROCESSOR_COUNT=1 taskset -c 3 python3 -B benchmarks/run.py retained --profile competitive-dictionary
DOTNET_PROCESSOR_COUNT=1 taskset -c 3 python3 -B benchmarks/run.py measure --profile competitive-dictionary --job short
DOTNET_PROCESSOR_COUNT=1 taskset -c 3 python3 -B benchmarks/run.py measure --profile competitive-sequence --job short
DOTNET_PROCESSOR_COUNT=1 taskset -c 3 python3 -B benchmarks/run.py measure --profile competitive-set --job short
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
| BCL ImmutableArray | 5174.76 | 18375.37 | 16440 | 0.57 / 0.50 | 1.41 / 12.61 |
| BCL ImmutableList | 1973.63 | 4183.11 | 1176 | 0.22 / 0.04 | 0.54 / 0.90 |
| **ValueArray** | 9091.12 | 15216.93 | 32888 | 1.00 / 1.00 | 2.47 / 25.22 |
| **ValueList** | 3673.64 | 11815.61 | 1304 | 0.40 / 0.04 | 1.00 / 1.00 |
| Badeend | 5871.02 | 27585.07 | 16456 | 0.65 / 0.50 | 1.60 / 12.62 |
| Trees | 11881.06 | 13074.25 | 560 | 1.31 / 0.02 | 3.23 / 0.43 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 4116.63 | 1556.03 | 16408 | 0.58 / 1.00 | 0.03 / 0.08 |
| BCL ImmutableList | 142466.71 | 277558.61 | 196632 | 20.09 / 11.95 | 0.93 / 1.00 |
| **ValueArray** | 7092.88 | 18437.88 | 16448 | 1.00 / 1.00 | 0.05 / 0.08 |
| **ValueList** | 152991.51 | 146646.69 | 196672 | 21.57 / 11.96 | 1.00 / 1.00 |
| Badeend | 5371.48 | 1560.79 | 16456 | 0.76 / 1.00 | 0.04 / 0.08 |
| Trees | 941177.89 | 8392299.05 | 45776 | 132.69 / 2.78 | 6.15 / 0.23 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 4829.48 | 17539.46 | 0 | 0.89 / — | 0.05 / — |
| BCL ImmutableList | 94287.05 | 413363.02 | 0 | 17.45 / — | 0.91 / — |
| **ValueArray** | 5404.05 | 24158.42 | 0 | 1.00 / — | 0.05 / — |
| **ValueList** | 103153.73 | 326592.97 | 0 | 19.09 / — | 1.00 / — |
| Badeend | 5210.90 | 2432.81 | 0 | 0.96 / — | 0.05 / — |
| Trees | 199006.51 | 1208394.69 | 0 | 36.83 / — | 1.93 / — |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1019.35 | 5750.73 | 0 | 0.41 / — | <0.01 / — |
| BCL ImmutableList | 1147384.15 | 3202564.16 | 0 | 457.69 / — | 4.12 / — |
| **ValueArray** | 2506.91 | 24170.24 | 0 | 1.00 / — | 0.01 / — |
| **ValueList** | 278541.24 | 315603.06 | 0 | 111.11 / — | 1.00 / — |
| Badeend | 1836.04 | 9748.86 | 0 | 0.73 / — | 0.01 / — |
| Trees | 2399776.45 | 2800705.99 | 0 | 957.26 / — | 8.62 / — |

**Indexed access (per access)**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1.15 | 3.22 | 0 | 0.53 / — | 0.02 / — |
| BCL ImmutableList | 34.83 | 44.74 | 0 | 16.23 / — | 0.59 / — |
| **ValueArray** | 2.15 | 8.25 | 0 | 1.00 / — | 0.04 / — |
| **ValueList** | 59.07 | 242.13 | 0 | 27.53 / — | 1.00 / — |
| Badeend | 1.87 | 1.82 | 0 | 0.87 / — | 0.03 / — |
| Trees | 175.95 | 124.38 | 0 | 82.00 / — | 2.98 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 4743.33 | 19350.88 | 16408 | 0.86 / 1.00 | 31.05 / 146.50 |
| BCL ImmutableList | 71.74 | 101.99 | 72 | 0.01 / <0.01 | 0.47 / 0.64 |
| **ValueArray** | 5483.83 | 5759.08 | 16448 | 1.00 / 1.00 | 35.89 / 146.86 |
| **ValueList** | 152.79 | 77.76 | 112 | 0.03 / 0.01 | 1.00 / 1.00 |
| Badeend | 5577.84 | 3640.95 | 16456 | 1.02 / 1.00 | 36.51 / 146.93 |
| Trees | 3471.97 | 30197.86 | 464 | 0.63 / 0.03 | 22.72 / 4.14 |

### Sets

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 23527.83 | 48893.42 | 5704 | 2.70 / 0.99 | 0.41 / 0.04 |
| BCL FrozenSet | 193903.33 | 309184.50 | 175304 | 22.21 / 30.31 | 3.35 / 1.12 |
| **ValueSet** | 8729.00 | 8338.52 | 5784 | 1.00 / 1.00 | 0.15 / 0.04 |
| **ValueHashSet** | 57854.57 | 181517.02 | 155880 | 6.63 / 26.95 | 1.00 / 1.00 |
| Badeend | 53991.94 | 76869.01 | 77896 | 6.19 / 13.47 | 0.93 / 0.50 |
| Trees | 43088.43 | 99432.67 | 4808 | 4.94 / 0.83 | 0.74 / 0.03 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 4083272.97 | 16404982.29 | 229456 | 1.01 / 1.00 | 62.96 / 2.94 |
| BCL FrozenSet | 288143.65 | 1385477.67 | 175241 | 0.07 / 0.76 | 4.44 / 2.25 |
| **ValueSet** | 4038336.13 | 5903936.16 | 229488 | 1.00 / 1.00 | 62.26 / 2.94 |
| **ValueHashSet** | 64858.33 | 15372.60 | 77936 | 0.02 / 0.34 | 1.00 / 1.00 |
| Badeend | 40892.75 | 73009.33 | 77896 | 0.01 / 0.34 | 0.63 / 1.00 |
| Trees | 10338585.59 | 19142960.73 | 344240 | 2.56 / 1.50 | 159.40 / 4.42 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 159526.06 | 151112.35 | 1 | 0.79 / — | 23.91 / — |
| BCL FrozenSet | 12290.21 | 140562.99 | 0 | 0.06 / — | 1.84 / — |
| **ValueSet** | 203043.02 | 190403.37 | 0 | 1.00 / — | 30.43 / — |
| **ValueHashSet** | 6671.85 | 2847.90 | 0 | 0.03 / — | 1.00 / — |
| Badeend | 8314.96 | 9116.15 | 0 | 0.04 / — | 1.25 / — |
| Trees | 255993.54 | 490510.50 | 0 | 1.26 / — | 38.37 / — |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 4332088.59 | 9705532.46 | 78040 | 1.85 / — | 119.44 / — |
| BCL FrozenSet | 162459.09 | 1028988.67 | 0 | 0.07 / — | 4.48 / — |
| **ValueSet** | 2340175.42 | 8456125.06 | 0 | 1.00 / — | 64.52 / — |
| **ValueHashSet** | 36269.13 | 145083.80 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 28165.14 | 194486.14 | 0 | 0.01 / — | 0.78 / — |
| Trees | 3822132.00 | 5205658.48 | 131752 | 1.63 / — | 105.38 / — |

**Membership lookup (50% hits)**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 35.51 | 76.20 | 0 | 0.59 / — | 6.08 / — |
| BCL FrozenSet | 4.99 | 24.46 | 0 | 0.08 / — | 0.85 / — |
| **ValueSet** | 60.18 | 245.46 | 0 | 1.00 / — | 10.30 / — |
| **ValueHashSet** | 5.84 | 5.39 | 0 | 0.10 / — | 1.00 / — |
| Badeend | 3.65 | 3.51 | 0 | 0.06 / — | 0.62 / — |
| Trees | 652.41 | 1282.03 | 136 | 10.84 / — | 111.67 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 1307.56 | 1677.06 | 832 | 1.97 / 0.96 | 0.07 / 0.01 |
| BCL FrozenSet | 141643.86 | 498175.36 | 175248 | 213.50 / 202.83 | 7.19 / 2.25 |
| **ValueSet** | 663.42 | 1720.43 | 864 | 1.00 / 1.00 | 0.03 / 0.01 |
| **ValueHashSet** | 19702.84 | 54769.21 | 77936 | 29.70 / 90.20 | 1.00 / 1.00 |
| Badeend | 37676.16 | 25188.94 | 77896 | 56.79 / 90.16 | 1.91 / 1.00 |
| Trees | 2104.53 | 1385.97 | 824 | 3.17 / 0.95 | 0.11 / 0.01 |

### Dictionaries

**16 edits + final snapshot**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 3714.86 | 4592.40 | 3176 | 0.64 / 0.96 | 0.04 / 0.02 |
| BCL FrozenDictionary | 425312.29 | 575010.04 | 243904 | 73.56 / 73.47 | 4.13 / 1.25 |
| **ValueDictionary** | 5781.69 | 20844.26 | 3320 | 1.00 / 1.00 | 0.06 / 0.02 |
| **ValueHashDictionary** | 102898.96 | 167703.68 | 194833 | 17.80 / 58.68 | 1.00 / 1.00 |
| Badeend (reusable) | 143382.88 | 597855.70 | 194672 | 24.80 / 58.64 | 1.39 / 1.00 |
| ImTools | 8041.53 | 20435.32 | 5080 | 1.39 / 1.53 | 0.08 / 0.03 |
| Trees | 346560.44 | 1132952.40 | 11584 | 59.94 / 3.49 | 3.37 / 0.06 |

**Construct from input**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 2603420.33 | 5677331.60 | 229448 | 1.04 / 1.00 | 28.22 / 2.36 |
| BCL FrozenDictionary | 635942.31 | 878525.71 | 469185 | 0.26 / 2.04 | 6.89 / 4.82 |
| **ValueDictionary** | 2492048.18 | 5630674.45 | 229480 | 1.00 / 1.00 | 27.01 / 2.36 |
| **ValueHashDictionary** | 92254.64 | 155283.63 | 97400 | 0.04 / 0.42 | 1.00 / 1.00 |
| Badeend | 65638.85 | 24270.29 | 97336 | 0.03 / 0.42 | 0.71 / 1.00 |
| ImTools | 3785965.21 | 11352834.18 | 1359120 | 1.52 / 5.92 | 41.04 / 13.95 |
| Trees | 15854797.46 | 12668187.40 | 390232 | 6.36 / 1.70 | 171.86 / 4.01 |

**Enumerate all entries**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 193979.65 | 596627.88 | 0 | 0.35 / — | 17.92 / — |
| BCL FrozenDictionary | 10935.34 | 17556.48 | 0 | 0.02 / — | 1.01 / — |
| **ValueDictionary** | 561122.55 | 1641746.55 | 0 | 1.00 / — | 51.84 / — |
| **ValueHashDictionary** | 10824.87 | 35461.07 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 11995.81 | 70233.62 | 0 | 0.02 / — | 1.11 / — |
| ImTools | 166903.77 | 163557.93 | 176 | 0.30 / — | 15.42 / — |
| Trees | 290007.32 | 757630.73 | 0 | 0.52 / — | 26.79 / — |

**Key lookup (50% hits)**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 39.96 | 56.44 | 0 | 0.81 / — | 5.92 / — |
| BCL FrozenDictionary | 7.14 | 14.97 | 0 | 0.15 / — | 1.06 / — |
| **ValueDictionary** | 49.16 | 254.59 | 0 | 1.00 / — | 7.29 / — |
| **ValueHashDictionary** | 6.75 | 4.20 | 0 | 0.14 / — | 1.00 / — |
| Badeend | 7.68 | 7.03 | 0 | 0.16 / — | 1.14 / — |
| ImTools | 51.13 | 19.44 | 0 | 1.04 / — | 7.58 / — |
| Trees | 1027.88 | 2177.67 | 136 | 20.91 / — | 152.38 / — |

**Single edit + snapshot**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1645.11 | 7164.69 | 432 | 0.79 / 0.93 | 0.03 / <0.01 |
| BCL FrozenDictionary | 831176.95 | 2960909.26 | 243904 | 399.76 / 525.66 | 16.08 / 2.50 |
| **ValueDictionary** | 2079.21 | 18113.86 | 464 | 1.00 / 1.00 | 0.04 / <0.01 |
| **ValueHashDictionary** | 51683.24 | 82924.24 | 97400 | 24.86 / 209.91 | 1.00 / 1.00 |
| Badeend | 96229.41 | 339540.74 | 97336 | 46.28 / 209.78 | 1.86 / 1.00 |
| ImTools | 343.44 | 815.28 | 200 | 0.17 / 0.43 | 0.01 / <0.01 |
| Trees | 33347.29 | 214027.91 | 1888 | 16.04 / 4.07 | 0.65 / 0.02 |

**Equal contents**

| Library / storage | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 3959802.60 | 2733246.01 | 0 | 3.20 / — | 119.98 / — |
| BCL FrozenDictionary | 31694.61 | 90998.40 | 0 | 0.03 / — | 0.96 / — |
| **ValueDictionary** | 1236272.57 | 5715190.50 | 0 | 1.00 / — | 37.46 / — |
| **ValueHashDictionary** | 33003.90 | 62077.92 | 0 | 0.03 / — | 1.00 / — |
| Badeend | 39748.17 | 41799.13 | 0 | 0.03 / — | 1.20 / — |
| ImTools | 1282556.65 | 7301954.16 | 176 | 1.04 / — | 38.86 / — |
| Trees | 4891066.85 | 1712532.63 | 557056 | 3.96 / — | 148.20 / — |


<!-- competitive:end -->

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

[All dictionary retention samples](../benchmark-retained-27fd8eb.json)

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
