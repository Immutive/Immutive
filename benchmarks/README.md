# Benchmarks

[日本語](README.ja.md) · [Complexity and memory](../docs/en/complexity.md)

Use these workloads to investigate construction cost, reads, snapshot updates, builders, value equality, hashing, allocations, and retained versions. They do not set performance promises or regression thresholds. Results belong in CI artifacts and issue/PR discussions, not in committed tables of historical measurements.

## Run

Run from the repository root with the SDK selected by `global.json`, Python 3, and access to NuGet when restoring BenchmarkDotNet 0.15.8. Set `DOTNET_EXE` if the SDK executable is not on `PATH`.

```sh
# Semantic checks, Release build, benchmark discovery, and a two-case BDN Dry job.
python3 benchmarks/run.py smoke

# Fifteen measured cases: five dictionary stores, three equivalent edit batches.
python3 benchmarks/run.py measure --profile core --job short

# Separate managed-heap retention experiment; twelve isolated process conditions.
python3 benchmarks/run.py retained

# Ordered dictionaries only: 24 BDN cases and four retention conditions.
python3 benchmarks/run.py measure --profile ordered --job short
python3 benchmarks/run.py retained --profile ordered

# Adaptive BDN measurements for a selected family.
python3 benchmarks/run.py measure --profile construction --job default
```

The dependency-free project also runs the semantic smoke directly:

```sh
dotnet run --project benchmarks/Immutive.ValueCollections.Benchmarks -c Release -- --smoke
```

`smoke` checks that the standard and value workloads produce the same contents, that edits change their targets, and that sources/previous builder snapshots survive. It does not time operations. Its BDN `Dry` job checks generated-project compilation and child-process execution; **Dry timings and allocation samples are not performance evidence**. A failed BDN validation, child build, execution, or empty measurement fails the command.

The `Benchmarks` workflow runs smoke, one ShortRun profile, and retention when relevant source or benchmark files change in a PR. Changes to ordered storage, the shared builders, or the ordered workload select `ordered`; other changes select `core`. It does not run both matrices for every PR. Manual dispatch selects a family and either ShortRun or the adaptive default job. Ordinary correctness CI remains separate. ShortRun on a shared GitHub runner is a useful observation; inspect uncertainty and warnings before drawing a performance conclusion, and repeat important comparisons on a quiet machine.

## Workload families

| Profile | Measured work |
| --- | --- |
| `core` | A 4,096-entry dictionary, 16 changed existing values, one returned snapshot; native BCL builder/private copy, repeated value updates, and value builder |
| `construction` | Direct and input-initialized builder construction of dictionaries, sets, arrays, and lists; specialized direct/incremental-builder construction |
| `read` | Mixed successful/unsuccessful dictionary and set lookups, indexed array/list reads, dictionary enumeration |
| `update` | One changed snapshot or a batch of 16 edits; categories and classes separate the operations |
| `equality` | Equal, independently constructed 4,096-element collections; standard structural operations and repeated value equality |
| `first-use` | First/repeated value equality and first/cached instance hashes, with fresh snapshots for each first-use iteration |
| `specialized` | Actual BCL immutable stack/queue operations; deque/multimap/priority-queue builder versus repeated value updates |
| `ordered` | A fixed 4,096-entry ordered dictionary: construction, mixed lookup, position reads, replacement, middle insertion/removal, 16-edit builders, concrete enumeration, equality, and first/cached hashes |

The common construction/read/single-update families use `N=32,4096`. Builder, equality, enumeration, and specialized families use one fixed size of 4,096. `all` is available as an explicit local profile, but runs substantially more cases and is not an automatic CI matrix.

For a narrower selection, use BDN directly:

```sh
dotnet run --project benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release -- --list flat
dotnet run --project benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release -- --filter '*ArrayBenchmarks*' --job short
```

## Comparison contracts

| Value representation | Standard .NET baseline |
| --- | --- |
| Array / persistent list | `ImmutableArray<int>` / `ImmutableList<int>` |
| Persistent hash / hash / sorted / frozen set | `ImmutableHashSet<int>` / `HashSet<int>` / `ImmutableSortedSet<int>` / `FrozenSet<int>` |
| Persistent hash / hash / sorted / sorted-array / frozen dictionary | `ImmutableDictionary<int,int>` / `Dictionary<int,int>` / `ImmutableSortedDictionary<int,int>` / `SortedList<int,int>` / `FrozenDictionary<int,int>` |
| Stack / queue | `ImmutableStack<int>` / `ImmutableQueue<int>` |
| Insertion-ordered dictionary | `OrderedDictionary<int,int>` with a private copy for every snapshot update |

Mutable BCL baselines copy before updating and hand off the private result; no baseline mutates the source while the value collection preserves it. Native immutable builders and frozen reconstruction produce the corresponding standard snapshots. The BCL mutable results rely on private ownership in the harness, whereas the public value APIs enforce immutable structure and carry equality policies. A standard batch can hand off its buffer because no builder escapes; a value builder's `Build()` must also preserve that snapshot if the builder is reused. Those API differences are part of interpreting construction and allocation overhead.

Inputs are prebuilt arrays with unique `int` keys and default comparison policies. Dictionary/set keys are an odd-multiplier permutation shuffled with seed 42; this is one reproducible distribution, not a collision stress test. Each lookup invocation makes 64 probes with 50% hits. BDN normalizes those methods to one probe. Array/list index methods also perform 64 indexed reads. Update batches are reported **per complete 16-edit batch**, including builder creation and snapshot construction. Every replacement differs from the original; set additions are absent keys.

Array construction, single updates, and builder batches return `ImmutableArray<int>` as a struct, without artificial boxing. Dictionary/set lookup and unordered dictionary enumeration use the common read-only interface on both sides. Ordered enumeration uses each concrete struct enumerator. Ordered position reads perform 64 indexed accesses and report one access. Single probe timings include loop and dispatch costs and do not imply a concrete-call latency.

BCL object identity hashes and reference equality are not value-semantic baselines. Equality uses `Span.SequenceEqual` for immutable arrays, sequence equality for lists/queues/ordered dictionaries, set equality for sets, and a count/lookup/value loop for unordered dictionaries. The default-int workload gives equivalent content results; the value API additionally checks its comparison-policy domain. Specialized queues preserve FIFO among equal priorities, so a mutable binary-heap `PriorityQueue` is not substituted as an equivalent update baseline. Specialized construction/edit comparisons are between paths of the same value type. String keys, custom comparers, adversarial collisions, and arbitrary branching histories require additional application-specific workloads.

## First use and memory

`FirstUseBenchmarks` and `OrderedFirstUseBenchmarks` share a setup that prepares 256 independent snapshots of 4,096 elements for each first-use iteration. First equality also gets an independent equal partner. Setup does not call equality or hashing on these fresh objects. Repeated cases use an equally sized population already compared/hashed in global setup. Each result is normalized per collection. A first hash calls the actual instance `GetHashCode()`; an uncached helper on an already-warmed instance is not used as a substitute.

Iteration setup forces one invocation per iteration. The 256-item batch reduces timer overhead, but fast cases can still have short iterations; heed BDN's minimum-iteration and uncertainty warnings, increase the batch size for a focused experiment if needed, and do not rank tiny differences from this diagnostic family. “First” refers to the collection's equality/hash/enumeration caches, not cold CPU caches or process startup. Setup allocations are outside the measured operation; first queue traversal can still allocate its reversal cache inside it.

BDN's `MemoryDiagnoser` reports allocated managed bytes and GC activity for the measured operation. It does not report the amount retained by all reachable versions. The separate retention command holds either the latest dictionary or the initial dictionary plus 64 successive changed snapshots, keeping `Count=4096`. The default compares persistent hash, copied hash, and frozen storage for the standard/value implementations in twelve conditions. `retained --profile ordered` runs only the four ordered standard/value and latest/all conditions. Each condition has its own process and five samples after warm-up.

Retention records the change in `GC.GetTotalMemory(true)` while a static root keeps the chosen versions alive, plus total current-thread allocation during construction/updates. Inputs exist before the baseline. Live-byte estimates include collection storage and root arrays; they exclude native/JIT memory, fragmentation, and input-owned data, and are not peak-memory measurements. Keep raw samples, including negative/noisy deltas. Do not treat a single small delta as an exact object-size measurement.

## Outputs

`artifacts/benchmarks/` contains commit/worktree/runtime context, logs, discovered benchmark methods, separate `dry/` and `measurement/<profile>/` BDN reports, and `retained/` JSON samples with a combined `summary.json`. CI uploads these files even when a step fails and retains them for 30 days. Inspect the measured commit, runtime, hardware, input, operation units, BDN confidence interval, warnings, and allocation columns together. Use issue/PR links for conclusions and historical comparisons.

## Primary references

- [BenchmarkDotNet 0.15.8 release](https://benchmarkdotnet.org/changelog/v0.15.8.html) and [published package](https://www.nuget.org/packages/BenchmarkDotNet/0.15.8). The project pins this stable version.
- [Command-line arguments](https://benchmarkdotnet.org/articles/guides/console-args.html): `--list flat` and `--filter` support focused execution; use the executable's `--help` for the pinned version.
- [Setup and cleanup](https://benchmarkdotnet.org/articles/features/setup-and-cleanup.html): “forcing `UnrollFactor=1` and `InvocationCount=1`.” This is why first-use cases are batched and their short-iteration warnings matter.
- [Diagnosers](https://benchmarkdotnet.org/articles/configs/diagnosers.html): allocation measurement uses `GC.GetAllocatedBytesForCurrentThread`; allocated bytes differ from live retained storage.
- [GC.GetTotalMemory](https://learn.microsoft.com/en-us/dotnet/api/system.gc.gettotalmemory?view=net-10.0): “The heap size, in bytes, excluding fragmentation.” Its collection request does not guarantee reclamation of all inaccessible memory.
