# Where the time goes

[日本語](PERFORMANCE.ja.md) · [Quick start](README.md)

For a million small numeric updates the struct rule came close to the handwritten median. For durable work, reducing the number of storage commits made the largest difference. Both conclusions depend on the workload.

## Handling events and issuing commands

For 1.0.0-rc.1 we sent one million events on one thread. Both implementations lock, guard reentry, check source and target, maintain versions and return rejection reasons and immutable command arrays. Each eight events contain four acceptances, two explicit refusals and two invalid proposals. Times are medians of 16 pairs in each of five processes. Ratios are medians of paired ratios. Bytes are maxima per million including startup.

| Commands per proposal | Hand ns/event | Handle ns/event | Ratio | Hand B | Handle B |
|---|---:|---:|---:|---:|---:|
| 0 | 47.48 | 76.35 | 1.61 | 80 | 112 |
| 1 | 56.14 | 83.88 | 1.50 | 24,000,080 | 24,000,112 |

[Samples](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/rc1/samples.csv) and [summary](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/rc1/costs.csv) cover the two handling cases from `--measure` below. One value-type command per proposal costs both implementations 24 MB across 750,000 arrays. Empty sequences allocate nothing per event after startup. The generic decision and result path adds about 28–29 ns/event. Immutable arrays let callers keep their commands safely. These figures exclude contention, external execution and storage.

We ran `measure` in `verify.py` against a package built with release settings from the [measured source](https://github.com/Immutive/Immutive/tree/00a52d09fcbcc83e0ad3217f896444485f18dc5ee38d9c2b0f68e90b15835049/products/StateMachines). At p95 across the 80 batch averages (rank 76), handwritten and Handle times were 55.618 and 90.070 ns with no command, 66.018 and 88.905 ns with one. Individual event latency was not measured.

When the application owns state, the mixed numeric workload took 5.92 ns by hand, 23.10 ns via delegate-based `Step` and 6.18 ns with a struct rule (hand median from the delegate comparison). None allocated. Start with a readable transition. Consider a struct rule when profiling identifies this cost and the application needs neither locking nor versions.

## Earlier measurements

The measurements below use the [beta implementation](https://github.com/Immutive/Immutive/tree/6635ccfe3e7297115f2c8b2afdc795281831e8cda590b5bad53a58455d0d24fd/products/StateMachines). A later change checks space for resolution evidence before writing. Large records incur extra serialization.

## In-memory transitions

[Stream comparison](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/CostProfile/README.md), 100 passes of 1,000,000 adjustments. Each path checks source, input, checked arithmetic and target. All resulting states, errors and acceptance flags agree. Times cover a complete pass on precomputed data. The [measurements](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/profile.csv) exclude reading and parsing the input file.

| Path | p50 ms | p95 ms | p99 ms | Million inputs/s at p50 | Allocated bytes per pass, median |
| --- | ---: | ---: | ---: | ---: | ---: |
| Handwritten | 3.228 | 5.175 | 6.752 | 309.8 | 0 |
| Delegate | 17.297 | 29.624 | 35.215 | 57.8 | 0 |
| Struct rule | 3.128 | 6.313 | 12.584 | 319.7 | 0 |

The paired median ratio for delegates was 5.35. Prefer the simple delegate unless the overhead matters. The struct rule allows specialization without a generator. Its p99 was higher than handwritten. These observations do not imply parity for arbitrary rules.

[80 pairs per case](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/costs.csv) compare initialization and calls using a second handwritten implementation with the same checks, retained receipts and simulated receiver. Binding a new definition and owner took 259 ns versus 131 ns. A synchronous request took 448 vs 686 ns, an already completed async call 329 vs 374 ns, and recovery from a missing reply 492 vs 510 ns. The storage representation differs. These numbers include bookkeeping and exclude durable writes, real suspension and the network.

## History and I/O

- Retaining 100,000 accepted requests and the in-memory log took about 39.8 MB after GC. Rebuilding the index from that existing log used an additional 6.52 MB and took 26.19 ms, compared with 2.26 ms at 10,000. Replay and retention grow linearly for fixed-size entries. Dictionary lookup is expected constant time.
- [One local file](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/disk-cost.csv) took 0.94 ms per request and 2.64 ms to reopen 128 receipts in the median of five trials. It reads all frames and cannot detect restoration of a complete older prefix.
- [Indexed storage](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/indexed-cost-summary.csv) checks a protected witness. In eight alternating pairs sharing the SQLite implementation, normal requests took 11.50 ms vs 12.01 ms handwritten, about 9.45 KB allocated per request on each side. Lost reply and retry took 12.95 vs 12.61 ms. This isolates the runner above storage. The single file offers different guarantees.
- [32 ready independent submissions](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/group-cost-summary.csv) required 64 commits individually or 2 grouped. The median total fell from 348.77 to 15.30 ms and throughput rose from 92 to 2,093 requests/s. Grouped caller wait p50/p95 was 15.30/20.51 ms. With a simulated 50 ms delay on the last of eight, the first result took 61.94 ms grouped or 10.67 ms in groups of four. For unpredictable delays use separate owners. [Method](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/GroupCost/README.md) and [isolation study](https://github.com/Immutive/Immutive/issues/459).

[Two million receipts](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/indexed-summary.csv) plus one unresolved request were reopened in a separate process. Indexed first open took 357 ms. Seven further opens in that process had a median of 0.320 ms. A single full file replay took 27.38 s. Indexed open retrieved two current rows totaling 879 bytes with no scan steps. Historical keys are looked up on demand. This excludes fixture creation, interrupted SQLite transaction recovery and external reconciliation. The first open includes JIT work. OS caches were not cleared. A separate run checked review, a new command and an old ID after restart.

## Reproduce

Run the following commands from `products/StateMachines` in the [source checkout](https://github.com/Immutive/Immutive/tree/main/products/StateMachines), which includes the test projects and measurement scripts.

Linux x64, four CPU quota, Xeon Platinum 8573C, local overlay filesystem, .NET SDK 10.0.405, runtime 10.0.16, SQLite 3.46.1. Run on an idle machine with at least 4 GB free for the large fixtures. No service is contacted. The dedicated measurements disable tiered compilation. Filesystem caching and VM scheduling vary. Allocations exclude native memory. Rebuilt history excludes the cost of generating the fixture.

```sh
python3 -B verify.py --measure artifacts/measurements --output packages
dotnet build tests/IndexedScale -c Release
python3 -B tests/IndexedScale/measure.py tests/IndexedScale/bin/Release/net10.0/IndexedScale.dll artifacts/large
```

An observed clean source pack including restore took 6.09 s. The workflow build took 4.29 s. Generating one 732-byte C# regression took 5.07 ms on first use, and building its consumer including restore took 4.05 s. These are single observations with tool startup included for builds. The library ships no build-time generator. Edit-time overhead in an IDE was not measured.
