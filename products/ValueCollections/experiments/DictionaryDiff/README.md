# Dictionary diff experiment (#17)

[日本語](README.ja.md)

From `products/ValueCollections`, run this opt-in probe outside normal CI.

```sh
dotnet build experiments/DictionaryDiff -c Release
DOTNET_TieredCompilation=0 dotnet experiments/DictionaryDiff/bin/Release/net10.0/DictionaryDiff.dll --dictionary-diff
```

The CSV compares a single persistent dictionary, 64 partitions scanned in full and the **same 64 partitions with shared roots skipped**. Compare the last two to isolate the benefit of skipping work. The flat constructor and partition builders also differ in construction cost. All modes recognize an identical snapshot. Only this experiment routes integer keys by unsigned comparer hash modulo partition count.

At 4,096 and 65,536 sequential keys, `same` keeps the original, `one`, `eight` and `spread` edit 64 values across 1, 8 or 64 partitions, `mixed` updates, deletes and inserts eight entries each, `dense` edits every value and `rebuilt` constructs the `one` target from independent input. After one warm-up, nine rounds rotate execution order. Each sample checks visited entries and ordered results against expected counts and a separate flat scan. Visits exclude root checks and lookup internals. Skipping helps only while untouched partitions stay shared.

Times in microseconds and current-thread allocations in bytes cover construction, batch update or rebuild, and sorted change materialization. The managed heap delta after forced GC holds both snapshots and the result. It excludes prepared inputs and native memory, can be noisy and does not measure peak use. Compare medians and ranges on the same host. The probe uses default integer equality. `DictionaryDiffExperiment` separately covers insertions, deletions, key/value representatives and rejection of mismatched comparer identities. No public diff API is implied.
