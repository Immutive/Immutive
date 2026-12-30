# Cost of checking a stream and keeping receipts

[日本語](README.ja.md)

Run on an otherwise idle .NET 10 host from the StateMachines directory. Use a fresh restore when rebuilding the same package version.

```sh
dotnet pack src/Immutive.StateMachines -c Release
dotnet build tests/CostProfile -c Release
DOTNET_TieredCompilation=0 dotnet tests/CostProfile/bin/Release/net10.0/CostProfile.dll > profile.csv
```

Append `--smoke` to the DLL invocation for a small correctness check. Exclude those timings from comparisons.

- **Stream.** Start at zero, accept adjustments in −20…20 and keep the balance nonnegative. The handwritten C# path, delegate-based machine and struct rule perform the same source, input, checked arithmetic and target checks. Compare every state, acceptance and error before timing. For 1,000, 100,000 and 1,000,000 precomputed inputs, warm up three times per path then rotate and reverse the order across 100 paired passes. Check final accepted count, balance and rejection count each time. The checksum packs accepted count and balance.
- **History.** Time 100 batches of 1,000 empty journal creations, bindings, snapshot reads and disposals with a shared rule and receiver. Separately measure seven builds and reopens per size. Build includes creation, key formatting, confirmed writes, a pre-sized log with two records per ID and the live index. Rebuild includes binding and indexing the retained log with existing keys. After timing, read every receipt, sum returned states, check the latest version and value, and require zero additional sends.
- **CSV.** Times and current-thread allocations cover a whole pass. Percentiles use nearest rank, with tails only for at least 100 samples. Throughput uses p50 time. The paired ratio is the median of per-pass time divided by handwritten time. Retained bytes estimate the change in managed heap after forced collections outside timing. Rebuild counts only additional live memory above the retained log. Blank cells are unmeasured. Heap noise, timer granularity and JIT settings matter. The process is warm, the receiver confirms immediately, and there is no disk or network I/O.
