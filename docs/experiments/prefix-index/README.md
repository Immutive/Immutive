# Immutive.PrefixSums

[日本語](README.ja.md)

Find the first time a running total crosses a limit after correcting an earlier entry. The previous sequence remains available. This local .NET 10 experiment from [#552](https://github.com/Immutive/Immutive/issues/552) has no package dependencies.

## Try a correction

```csharp
using System;
using Immutive.PrefixSums;

var stock = PrefixSumIndex.Create([8, -9, 5]);
Console.WriteLine(stock.IndexOfFirstOutside(0, 10)); // 1
var revised = stock.SetItem(1, -3);
Console.WriteLine(revised.IndexOfFirstOutside(0, 10)); // -1
Console.WriteLine(revised.Total); // 10

var ledger = PrefixSumIndex.Create([500, -800, 600]);
Console.WriteLine(ledger.IndexOfFirstOutside(-200, Int128.MaxValue)); // 1
Console.WriteLine(ledger.SetItem(0, 600).CheckedSum()); // 400
```

The original stock ends at 4 units but drops below zero after the second movement. The correction permits a final count of exactly 10. The second example uses cents and allows an overdraft of 200. The caller chooses the unit, ordering, opening entry and bounds.

## Contract

- `Create(ReadOnlySpan<long>)` copies entries in O(n) time and space. Keep the source stable during the call. Concurrent readers and independent edits are safe after construction.
- `Count` counts all entries. The indexer and `SetItem` use zero-based positions in O(log n) time. Both reject invalid positions with `ArgumentOutOfRangeException`. Replacing one entry allocates O(log n) space. Only the path and a block of at most 32 values need copying. Holding old versions keeps their data alive.
- `IndexOfFirstOutside(minimum, maximum)` checks **after** each entry. Both bounds are inclusive. It returns the first violating position in O(log n) time and returns -1 in O(1) if all entries pass, including an empty sequence. Reversed bounds throw `ArgumentException`.
- `Total` returns an exact `Int128` sum in O(1) time. `CheckedSum()` returns a `long` in O(1) and throws `OverflowException` if any intermediate sum would overflow signed 64-bit addition in order. Both return zero for an empty input. For `[long.MaxValue, 1, -1]`, the final total fits and `CheckedSum()` still throws.
- For an insertion, deletion or reorder, build a new index. The library does not track another collection, rewrite C# calls or handle decimal rounding. Direct scans can be cheaper for short series, one-off queries and early failures.

## Run locally

From this experiment directory with the .NET 10 SDK, build a local package. Then use a fresh console project and paste the example into `Program.cs`.

```sh
dotnet pack src -c Release -o artifacts/feed -p:NuGetAudit=false
dotnet new console -o artifacts/Demo --framework net10.0 --no-restore
dotnet add artifacts/Demo package Immutive.PrefixSums --version 0.1.0-alpha.1 --source artifacts/feed
dotnet run --project artifacts/Demo --no-restore
```

The repository also includes a fully automated check with an isolated package cache and a new console project. Use Python 3.10 or later. Run the optional benchmark without competing builds. Supply a new output file.

```sh
python3 run.py
python3 run.py --measure artifacts/recheck.csv
```

See the [experiment report in Japanese](results.ja.md) for the workloads, break-even points, memory costs and unsupported cases.
