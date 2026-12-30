# Can a single edit avoid a new checked sum?

[日本語](README.ja.md)

A bounded summary can prove some replacements, insertions and removals safe without hiding the first overflowing addition. This is the [#462](https://github.com/Immutive/Immutive/issues/462) experiment on main `c708e0e`. It calls the trial code directly. It measures neither interception nor automatic discovery. The project compiles the same checkout's ValueCollections runtime sources and imports its Source Link target.

## Reproduce

From this directory with .NET SDK 10.0.405, run the checks first. Run timing alone.

```sh
dotnet run -c Release
DOTNET_TieredCompilation=0 dotnet bin/Release/net10.0/Prefix.dll --bench > results.csv
```

## Why the check works

Only sequential LINQ sums of Int32 or Int64 on ImmutableList and ValueList are considered. For `[MaxValue, 0, -1]`, changing 0 to 1 still gives a mathematical total of MaxValue. LINQ throws on its second addition. A final range check would wrongly return a result.

- **Prefix** keeps bounds [L,U] on all previous partial sums including zero. A single edit of difference d leaves each new partial sum equal to some old one, or that old one plus d. Use [L+min(0,d), U+max(0,d)]. Treat an absent term as zero.
- **Signed** updates the exact sums of negative and positive terms separately. Every partial sum lies between them, even after a reorder. A reorder has no single-edit proof in the Prefix trial and must be observed afresh.
- **Both** intersects the two intervals. This also limits the drift caused by repeatedly replacing one row. Int128 suffices for any Int32 count of Int64 terms. If a bound falls outside the result type, scan in order with checked addition.

A cursor keeps one weak source identity and a fixed-size summary, with no link to earlier edits. The combined data are three totals of the result type and two Int128 values. No row cache is required. A mismatch or collected source requires a scan. The edit itself supplies its position and source. A failed edit or scan never publishes a new result. A direct tree edit with evidence costs O(log n) including the old-row lookup. Scans cost O(n). A full array of terms would take O(n) extra space.

## Checks and comparison

For each integer type, enumerate lists of length 0–4 over MinValue, -1, 0, 1 and MaxValue with a successful predecessor. Compare each single edit to LINQ. Of 18,001 edits, 5,402 throw, including 1,600 with a representable final total. Of the 12,599 successes, Prefix, Signed and Both prove 10,499, 7,211 and 11,387 safe respectively. The positive subtotal alone answers `Any(x => x > 0)`. Replacing it with `Sum() > 0` disagrees on 203 initial lists. A checked sum must still preserve exceptions. Both tree types also cover 2,000 seeded edits per mode, branches, a held change, unrelated calls, failed updates and collection of the source.

Seven batches rotate and reverse the cases. Each checks the initial result and every edit against precomputed LINQ answers. Seed cost includes creating the cursor and scanning once after warm-up. Edit cost includes SetItem, the sum, route counting and answer comparison. Allocation is per-thread bytes. Hand specializes the signed method for Int64 replacements with the same weak identity and checked fallback. All use the same immutable interface. The limit case alternates a row near MaxValue. One million rows use eight edits per batch. Timing excludes construction of the initial list, model binding, UI, concurrent callers, JIT startup and code generation. No product default follows from these measurements alone.

## One run

[Raw samples](results.csv) from `046a27f`, .NET 10.0.16, Linux x64, single thread. Each cell gives LINQ / Both / Hand medians for one million rows. The last column is the median of the seven paired edit time ratios and their range.

| List | Seed (ms) | Edit (µs) | Bytes/edit | Both / Hand |
|---|---|---|---|---|
| ImmutableList | 58.37 / 77.58 / 76.82 | 67,302 / 9.93 / 9.88 | 1008 / 936 / 936 | 1.02 (0.88–4.20) |
| ValueList | 65.20 / 66.89 / 68.31 | 60,412 / 10.60 / 10.75 | 1048 / 976 / 976 | 1.03 (0.50–7.24) |

Seed allocations were 72 / 192 / 160 B. All eight updates avoided a second traversal in Both and Hand. For four rows near the limit, Signed rescanned all 8,192 edits per batch and Both rescanned 4,096. The median paired Signed/LINQ time ratio rose to 1.33 on ImmutableList and 1.07 on ValueList. Shared-host variability and few large edits preclude ranking similar variants. One-off sums still pay for preparation. Recheck source tracking and recovery costs on real call sites before using these results.
