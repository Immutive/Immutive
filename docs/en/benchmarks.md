# Benchmarks and competitive comparison

[日本語](../ja/benchmarks.md) · [Complexity](complexity.md) · [All 142 cases (CSV)](../benchmark-results-49669180104.csv)

## Measurement conditions

Development measurements on 2026-12-16, run 49669180104, head 7985a433, .NET 10.0.16, SDK 10.0.405, BenchmarkDotNet 0.15.8, Linux x64. Competitors: BCL, Badeend.ValueCollections 0.3.2, ImTools.dll 4.0.0, TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74. ShortRun: one launch, three warmups and three measurements. Error is the 99.9% confidence interval half-width. CPUs are recorded in the CSV. Workload: 4096 int entries, seed 42; lookup normalized per operation from 64 operations (50% hits for dictionaries and sets). Batches include 16 edits and final snapshot creation. Equality compares independently constructed equal contents, not BCL reference equality. Do not calculate speedups across CPUs. These are pre-RC development measurements, not a complete rerun of the released RC.

## Choosing storage

Consider persistent storage for frequent edits and retained histories, hash/frozen storage for read-heavy workloads, and arrays for contiguous sequences. ValueArray equality is close to BCL Span, while Badeend has a lower mean in this run. Competitors win some operations; no universal superiority is claimed. Reusable Build differs from terminal competitor Build. External UnsafeMoveFrom requires exclusive ownership.

## Competitive comparison: 114 cases

Times are ns/op and allocation is B/op. The 142-case CSV also includes ownership transfer and comparer-specific equality.

| Profile | Method | Mean (ns/op) | Error (ns/op) | Allocated (B/op) |
|---|---|---:|---:|---:|
| sequence | BclArrayBatch | 875.56 | 38.31 | 16440 |
| sequence | BclListBatch | 930.45 | 65.80 | 1176 |
| sequence | ValueArrayBatch | 1910.72 | 1526.16 | 32888 |
| sequence | ValueListBatch | 1000.02 | 78.35 | 1264 |
| sequence | BadeendBatch | 922.22 | 218.67 | 16456 |
| sequence | TreeBatch | 1849.47 | 146.47 | 520 |
| sequence | BclArrayConstruct | 796.73 | 141.74 | 16408 |
| sequence | BclListConstruct | 54005.16 | 19102.56 | 196632 |
| sequence | ValueArrayConstruct | 881.38 | 272.03 | 16448 |
| sequence | ValueListConstruct | 52640.62 | 4468.35 | 196672 |
| sequence | BadeendConstruct | 868.93 | 61.26 | 16456 |
| sequence | TreeConstruct | 116214.58 | 17666.00 | 45776 |
| sequence | BclArrayEnumerate | 1909.24 | 129.77 | 0 |
| sequence | BclListEnumerate | 30227.79 | 1292.68 | 0 |
| sequence | ValueArrayEnumerate | 1911.57 | 19.32 | 0 |
| sequence | ValueListEnumerate | 30524.97 | 199.50 | 0 |
| sequence | BadeendEnumerate | 2218.92 | 129.07 | 0 |
| sequence | TreeEnumerate | 54195.09 | 3141.55 | 0 |
| sequence | BclArrayEquality | 219.67 | 15.03 | 0 |
| sequence | BclListEquality | 349342.81 | 172498.66 | 0 |
| sequence | ValueArrayEquality | 222.96 | 8.17 | 0 |
| sequence | ValueListEquality | 88559.39 | 3316.53 | 0 |
| sequence | BadeendEquality | 196.11 | 14.97 | 0 |
| sequence | TreeEquality | 757107.64 | 123501.42 | 0 |
| sequence | BclArrayIndex | 0.39 | 0.03 | 0 |
| sequence | BclListIndex | 9.62 | 1.41 | 0 |
| sequence | ValueArrayIndex | 0.50 | 0.06 | 0 |
| sequence | ValueListIndex | 10.90 | 0.42 | 0 |
| sequence | BadeendIndex | 0.70 | 0.05 | 0 |
| sequence | TreeIndex | 70.82 | 3.99 | 0 |
| sequence | BclArraySnapshot | 801.59 | 57.01 | 16408 |
| sequence | BclListSnapshot | 25.55 | 4.14 | 72 |
| sequence | ValueArraySnapshot | 871.12 | 232.78 | 16448 |
| sequence | ValueListSnapshot | 36.24 | 3.02 | 112 |
| sequence | BadeendSnapshot | 903.55 | 84.39 | 16456 |
| sequence | TreeSnapshot | 713.50 | 22.04 | 464 |
| set | BclSetBatch | 3458.24 | 16.00 | 5704 |
| set | FrozenBatch | 70093.90 | 354.67 | 175304 |
| set | ValueSetBatch | 3597.73 | 15.63 | 5784 |
| set | ValueHashSetBatch | 12919.93 | 6516.81 | 155880 |
| set | BadeendBatch | 21098.00 | 2291.03 | 77896 |
| set | TreeBatch | 16042.09 | 428.77 | 4776 |
| set | BclSetConstruct | 955691.85 | 104075.96 | 229456 |
| set | FrozenConstruct | 67019.89 | 5399.71 | 175208 |
| set | ValueSetConstruct | 980222.55 | 213725.94 | 229488 |
| set | ValueHashSetConstruct | 21841.41 | 602.25 | 77936 |
| set | BadeendConstruct | 17704.48 | 1455.87 | 77896 |
| set | TreeConstruct | 3974706.18 | 333814.94 | 344240 |
| set | BclSetEnumerate | 69317.07 | 1365.94 | 0 |
| set | FrozenEnumerate | 1849.31 | 38.88 | 0 |
| set | ValueSetEnumerate | 67735.94 | 2521.33 | 0 |
| set | ValueHashSetEnumerate | 3524.00 | 63.07 | 0 |
| set | BadeendEnumerate | 3745.83 | 110.55 | 0 |
| set | TreeEnumerate | 90141.78 | 29634.07 | 0 |
| set | BclSetEquality | 997956.51 | 27972.77 | 78040 |
| set | FrozenEquality | 8472.46 | 434.98 | 0 |
| set | ValueSetEquality | 982884.99 | 67979.28 | 0 |
| set | ValueHashSetEquality | 15289.38 | 1112.08 | 0 |
| set | BadeendEquality | 11017.58 | 1732.95 | 0 |
| set | TreeEquality | 1956522.00 | 107674.80 | 131752 |
| set | BclSetLookup | 12.79 | 0.25 | 0 |
| set | FrozenLookup | 2.15 | 0.17 | 0 |
| set | ValueSetLookup | 17.51 | 1.59 | 0 |
| set | ValueHashSetLookup | 2.48 | 0.09 | 0 |
| set | BadeendLookup | 2.07 | 0.04 | 0 |
| set | TreeLookup | 376.10 | 27.34 | 136 |
| set | BclSetSnapshot | 317.43 | 2.72 | 832 |
| set | FrozenSnapshot | 70805.15 | 5361.98 | 175248 |
| set | ValueSetSnapshot | 326.36 | 6.89 | 864 |
| set | ValueHashSetSnapshot | 6315.51 | 1458.33 | 77936 |
| set | BadeendSnapshot | 20945.91 | 427.22 | 77896 |
| set | TreeSnapshot | 1268.72 | 5.49 | 824 |
| dictionary | BclImmutableBatch | 1390.02 | 227.03 | 3176 |
| dictionary | BclFrozenBatch | 66931.50 | 23520.71 | 243904 |
| dictionary | ValuePersistentBatch | 1424.60 | 188.24 | 3320 |
| dictionary | ValueHashBatch | 20793.85 | 1068.30 | 194833 |
| dictionary | BadeendBatch | 15934.02 | 2675.26 | 97336 |
| dictionary | ImToolsBatch | 1735.18 | 537.42 | 5080 |
| dictionary | TreesBatch | 23604.36 | 1012.59 | 11552 |
| dictionary | BclImmutableConstruct | 767225.80 | 30812.08 | 229448 |
| dictionary | BclFrozenConstruct | 130923.58 | 7452.21 | 469186 |
| dictionary | ValuePersistentConstruct | 753224.64 | 51988.50 | 229480 |
| dictionary | ValueHashConstruct | 34459.96 | 6405.19 | 97432 |
| dictionary | BadeendConstruct | 16234.44 | 7576.01 | 97336 |
| dictionary | ImToolsConstruct | 935429.47 | 50592.72 | 1359120 |
| dictionary | TreesConstruct | 2981125.50 | 160065.43 | 390232 |
| dictionary | BclImmutableEnumerate | 56776.99 | 1858.43 | 0 |
| dictionary | BclFrozenEnumerate | 3212.82 | 58.70 | 0 |
| dictionary | ValuePersistentEnumerate | 58267.52 | 2766.60 | 0 |
| dictionary | ValueHashEnumerate | 2858.32 | 79.20 | 0 |
| dictionary | BadeendEnumerate | 3249.99 | 43.90 | 0 |
| dictionary | ImToolsEnumerate | 45339.86 | 3277.75 | 176 |
| dictionary | TreesEnumerate | 63864.93 | 2030.24 | 0 |
| dictionary | BclImmutableMixedLookup | 8.16 | 0.26 | 0 |
| dictionary | BclFrozenMixedLookup | 2.03 | 0.09 | 0 |
| dictionary | ValuePersistentMixedLookup | 8.95 | 0.13 | 0 |
| dictionary | ValueHashMixedLookup | 2.27 | 0.06 | 0 |
| dictionary | BadeendMixedLookup | 2.92 | 0.21 | 0 |
| dictionary | ImToolsMixedLookup | 15.74 | 0.31 | 0 |
| dictionary | TreesMixedLookup | 259.66 | 4.28 | 136 |
| dictionary | BclImmutableSnapshot | 143.02 | 10.07 | 432 |
| dictionary | BclFrozenSnapshot | 68710.47 | 7287.74 | 243904 |
| dictionary | ValuePersistentSnapshot | 143.38 | 8.70 | 464 |
| dictionary | ValueHashSnapshot | 10607.41 | 4763.19 | 97400 |
| dictionary | BadeendSnapshot | 17545.87 | 3225.52 | 97336 |
| dictionary | ImToolsSnapshot | 59.17 | 9.98 | 200 |
| dictionary | TreesSnapshot | 2102.65 | 85.82 | 1824 |
| dictionary | BclImmutableContentEquals | 238493.91 | 5529.06 | 0 |
| dictionary | BclFrozenContentEquals | 9110.67 | 280.66 | 0 |
| dictionary | ValuePersistentNativeEquals | 235694.40 | 16042.28 | 0 |
| dictionary | ValueHashNativeEquals | 12612.16 | 190.44 | 0 |
| dictionary | BadeendNativeEquals | 11769.18 | 384.42 | 0 |
| dictionary | ImToolsContentEquals | 281401.50 | 2678.67 | 176 |
| dictionary | TreesContentEquals | 1407006.76 | 57491.34 | 557056 |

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

## Reproduction and sources

Check out the measured commit and use the profiles and filters in the benchmark guide. Record measurements of current code as a separate run. Hosted runner measurements are not performance guarantees.

- [142-case measurement](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7753030395)
- [#34](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7763990655), [#35](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764321462), [#36](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764530292), [#37](https://github.com/Immutive/ValueCollections/issues/37), [#38](https://github.com/Immutive/ValueCollections/issues/38)
- [Benchmark guide](https://github.com/Immutive/ValueCollections/blob/main/benchmarks/README.md)
