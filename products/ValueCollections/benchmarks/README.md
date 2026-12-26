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

# Ordered and sorted-array snapshots: 34 BDN cases and six retention conditions.
python3 benchmarks/run.py measure --profile ordered --job short
python3 benchmarks/run.py retained --profile ordered

# Pinned third-party collections, equivalent immutable snapshot results.
python3 benchmarks/run.py measure --profile competitive-dictionary --job short
python3 benchmarks/run.py measure --profile competitive-sequence --job short
python3 benchmarks/run.py measure --profile competitive-set --job short
python3 benchmarks/run.py retained --profile competitive-dictionary

# Default/custom equality paths and ownership transfer, including allocation probes.
python3 benchmarks/run.py measure --profile equality-paths --job short
python3 benchmarks/run.py measure --profile ownership --job short

# Adaptive BDN measurements for a selected family.
python3 benchmarks/run.py measure --profile construction --job default
```

The dependency-free project also runs the semantic smoke directly:

```sh
dotnet run --project benchmarks/Immutive.ValueCollections.Benchmarks -c Release -- --smoke
```

`smoke` checks that the standard and value workloads produce the same contents, that edits change their targets, and that sources/previous builder snapshots survive. It does not time operations. Its BDN `Dry` job checks generated-project compilation and child-process execution; **Dry timings and allocation samples are not performance evidence**. A failed BDN validation, child build, execution, or empty measurement fails the command.

The `Benchmarks` workflow selects bounded profiles when relevant source or benchmark files change in a PR. Changes to competitive workloads, shared inputs, the benchmark dependency project, execution entry point, runner, or workflow run the three competitive profiles as separate jobs. Changes to the represented array/list/dictionary/set implementations select the corresponding competitive family; common equality changes select all three. The array equality and ownership source/workload paths also select their focused profiles. Changes to ordered or sorted-array storage, shared builders, or the ordered workload also select `ordered`; remaining changes select `core`. Manual dispatch selects one family and either ShortRun or the adaptive default job. Each job runs semantic smoke first; dictionary profiles also run isolated retention experiments. Ordinary correctness CI remains separate. ShortRun on a shared GitHub runner is a useful observation; inspect uncertainty and warnings before drawing a performance conclusion, and repeat important comparisons on a quiet machine.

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
| `ordered` | A fixed 4,096-entry ordered dictionary: construction, mixed lookup, position reads, replacement, middle insertion/removal, 16-edit builders, concrete enumeration, equality, and first/cached hashes. Also compares rebuilding and copying ordered and sorted-array snapshots, plus insert/build/remove at three positions. |
| `competitive-dictionary` | Seven implementations, 4,096 entries: construction, concrete lookup, single update, 16-edit final snapshot, enumeration, and content equality |
| `competitive-sequence` | Six implementations, 4,096 entries: construction, indexed reads, single update, 16-edit final snapshot, enumeration, and content equality |
| `competitive-set` | Six implementations, 4,096 entries: construction, concrete lookup, single addition, 16-addition final snapshot, enumeration, and content equality |
| `equality-paths` | Sixteen array comparisons: BCL Span/ValueArray, 32/4,096 elements, default/custom comparer, independent equal/last-different contents |
| `ownership` | Twelve cases: fresh BCL source plus copy/unsafe adoption for arrays/hash sets/dictionaries, and 16-edit Build/MoveToImmutable batches; separate wrapper-allocation probe |

The common construction/read/single-update families and focused array equality paths use `N=32,4096`. The original builder, equality, enumeration, and specialized families use one fixed size of 4,096. `all` is available as an explicit local profile, but runs substantially more cases and is not an automatic CI matrix.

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

Mutable BCL baselines copy before updating and hand off the private result; no baseline mutates the source while the value collection preserves it. Native immutable builders and frozen reconstruction produce the corresponding standard snapshots. The BCL mutable results rely on private ownership in the harness, whereas ordinary value constructors enforce immutable structure and carry equality policies. A standard batch can hand off its buffer because no builder escapes; a value builder's `Build()` must also preserve that snapshot if the builder is reused. `MoveToImmutable()` resets the builder, and `UnsafeMoveFrom` additionally requires the caller to stop using every alias of the transferred mutable storage. Those API differences are part of interpreting construction and allocation overhead.

## Ownership and equality paths

The `ownership` construction cases include allocating and populating a fresh external `int[]`, `HashSet<int>`, or `Dictionary<int,int>` and then producing a value collection. The copy and unsafe-transfer cases use the same 4,096-item input and both include source creation. Transfer includes resetting the source variable to an empty collection. Builder cases include creating a builder from an existing immutable snapshot, applying sixteen actual changes, and returning the final `Build()` or `MoveToImmutable()` result. A moved builder is empty and reusable; its previous result must survive later edits. These cases use a full-capacity array builder; spare-capacity draining can require a copy and is not represented by its timing.

`measure --profile ownership` also writes `ownership-allocation.json`. This probe allocates distinct input buffers and result-root arrays before measuring `GC.GetAllocatedBytesForCurrentThread`. Each buffer is used once, and saved aliases are dropped before transfer. For each of three types, copy/transfer paths and sizes 32/4,096, it warms the exact path and records five batches of 64 wrappers. It includes the wrapper and either copied storage or the new empty replacement. It excludes input construction, JIT/native memory and result-root arrays. These are allocation counts, **not wrapper-only timings or retained/peak memory**. The regular BDN construction cases supply the end-to-end timing; an iteration-setup microbenchmark is not used to suggest a misleading transfer latency.

The `equality-paths` profile compares independently constructed arrays with one shared comparison policy. Its modulo-17 inputs differ as integers while remaining equal under the custom policy; last-different cases change the final residue. BCL Span equality receives the same comparer. This separates the default fast path from the comparer fallback and successful full scans from late failure. It does not benchmark first-use hashes or replace semantic tests for other element types.

Inputs are prebuilt arrays with unique `int` keys and default comparison policies. Dictionary/set keys are an odd-multiplier permutation shuffled with seed 42; this is one reproducible distribution, not a collision stress test. Each lookup invocation makes 64 probes with 50% hits. BDN normalizes those methods to one probe. Array/list index methods also perform 64 indexed reads. Update batches are reported **per complete 16-edit batch**, including builder creation and snapshot construction. Every replacement differs from the original; set additions are absent keys.

Array construction, single updates, and builder batches return `ImmutableArray<int>` as a struct, without artificial boxing. In the original BCL/value families, dictionary/set lookup and unordered dictionary enumeration use the common read-only interface on both sides. Ordered and competitive families use the concrete API described below. Ordered position reads perform 64 indexed accesses and report one access. Single probe timings include loop and dispatch costs and do not imply a concrete-call latency.

BCL object identity hashes and reference equality are not value-semantic baselines. Equality uses `Span.SequenceEqual` for immutable arrays, sequence equality for lists/queues/ordered dictionaries, set equality for sets, and a count/lookup/value loop for unordered dictionaries. The default-int workload gives equivalent content results; the value API additionally checks its comparison-policy domain. Specialized queues preserve FIFO among equal priorities, so a mutable binary-heap `PriorityQueue` is not substituted as an equivalent update baseline. Specialized construction/edit comparisons are between paths of the same value type. String keys, custom comparers, adversarial collisions, and arbitrary branching histories require additional application-specific workloads.

## Competitive collections

Only the BenchmarkDotNet project references the pinned third-party packages. They are absent from the product package and dependency-free smoke project.

| Package | Version / license | Selected public types |
| --- | --- | --- |
| [Badeend.ValueCollections](https://www.nuget.org/packages/Badeend.ValueCollections/0.3.2) | 0.3.2 / MIT | ValueDictionary, ValueList, ValueSet; immutable contents with native value equality |
| [ImTools.dll](https://www.nuget.org/packages/ImTools.dll/4.0.0) | 4.0.0 / MIT | ImHashMap with the consistent int-specialized API; persistent updates |
| [TunnelVisionLabs.Collections.Trees](https://www.nuget.org/packages/TunnelVisionLabs.Collections.Trees/1.0.0-alpha.74) | 1.0.0-alpha.74 / MIT / prerelease | ImmutableTreeDictionary, ImmutableTreeList, ImmutableTreeSet |

`ImTools.dll` is the published assembly package; the `ImTools` source package is not recompiled into this benchmark. Trees is an explicitly selected prerelease, not a stable-release recommendation. Package identities resolved by NuGet are saved in `dependencies.json`.

The dictionary family compares these three packages with BCL ImmutableDictionary/FrozenDictionary and Immutive ValueDictionary/ValueHashDictionary. The sequence family compares Badeend/Trees with BCL ImmutableArray/ImmutableList and Immutive ValueArray/ValueList. The set family compares Badeend/Trees with BCL ImmutableHashSet/FrozenSet and Immutive ValueSet/ValueHashSet. BCL mutable-copy, sorted, frozen-value, ordered, and specialized alternatives remain in the original profiles.

All competitive cases use 4,096 default-int elements from the same deterministic input. Lookup/index cases contain 64 operations and are normalized per operation. Enumeration and equality are per complete collection; a batch is the complete 16-edit operation including builder/private-buffer creation and final snapshot construction. Replacement values differ from their originals, and set additions are absent. Single updates preserve the source. Constructors use public bulk APIs where available; ImTools uses repeated pure AddOrUpdate because its int-specialized representation is not mixed with generic unchecked bulk construction. Its batch also uses 16 persistent updates, since no equivalent builder is available.

Concrete APIs are used consistently for competitive lookups and enumeration, including ImTools' Enumerate method. Do not combine these timings with an interface-dispatch profile as if they were the same operation. ImmutableArray results remain unboxed, and its final batch uses MoveToImmutable to hand off the exact-size private buffer once. Frozen snapshots are rebuilt from a private mutable buffer. Every benchmark result is returned or reduced to a scalar consumed by BDN.

Badeend's Build ends the builder's editable lifetime; Immutive's Build permits later edits without changing the returned snapshot. The competitive batch measures one final snapshot and does not reuse that builder. For repeated intermediate Badeend snapshots the appropriate copying API is ToValueDictionary/ToValueList/ToValueSet; performance from terminal Build does not establish the cost of that different use case. Semantic smoke checks the actual snapshot and builder behavior before timing.

Equality compares independently constructed equal contents. Native value Equals is used for Badeend/Immutive; BCL/Trees/ImTools use structural operations. ImTools' Count traverses the map and is included where the comparison needs a count. Identity equality or identity hashes are never substituted. Equality here is warmed repeated work; use the separate first-use profiles for cache-sensitive Immutive measurements. Default-int content equivalence does not imply interchangeable APIs, comparison-policy domains, null behavior, or builder lifetimes.

The smoke command checks all competitive operations and source preservation. It is a bounded correctness check for the benchmark setup, not a verification of third-party libraries. These workloads cover one size and distribution; they do not establish universal speed rankings, asymptotic complexity, string/custom-comparer/collision performance, or performance on older runtimes. Retention currently compares dictionaries only.

## First use and memory

`FirstUseBenchmarks` and `OrderedFirstUseBenchmarks` share a setup that prepares 256 independent snapshots of 4,096 elements for each first-use iteration. First equality also gets an independent equal partner. Setup does not call equality or hashing on these fresh objects. Repeated cases use an equally sized population already compared/hashed in global setup. Each result is normalized per collection. A first hash calls the actual instance `GetHashCode()`; an uncached helper on an already-warmed instance is not used as a substitute.

Iteration setup forces one invocation per iteration. The 256-item batch reduces timer overhead, but fast cases can still have short iterations; heed BDN's minimum-iteration and uncertainty warnings, increase the batch size for a focused experiment if needed, and do not rank tiny differences from this diagnostic family. “First” refers to the collection's equality/hash/enumeration caches, not cold CPU caches or process startup. Setup allocations are outside the measured operation; first queue traversal can still allocate its reversal cache inside it.

BDN's `MemoryDiagnoser` reports allocated managed bytes and GC activity for the measured operation. It does not report the amount retained by all reachable versions. The separate retention command holds either the latest dictionary or the initial dictionary plus 64 successive changed snapshots, keeping `Count=4096`. The default compares persistent hash, copied hash, and frozen storage for the standard/value implementations in twelve conditions. `retained --profile ordered` runs the four ordered standard/value and latest/all conditions plus two SortedArray builder conditions (latest/all). The latter replace one key per build and retain only the selected snapshots, not the builder. Each condition has its own process and five samples after warm-up.

Retention records the change in `GC.GetTotalMemory(true)` while a static root keeps the chosen versions alive, plus total current-thread allocation during construction/updates. Inputs exist before the baseline. Live-byte estimates include collection storage and root arrays; they exclude native/JIT memory, fragmentation, and input-owned data, and are not peak-memory measurements. Keep raw samples, including negative/noisy deltas. Do not treat a single small delta as an exact object-size measurement.

`retained --profile competitive-dictionary` applies that same protocol to all seven dictionary implementations: 14 isolated process conditions, five samples each, latest-only or initial-plus-64 changed snapshots. The root array stores only final immutable snapshots; temporary builders and copies contribute to allocation, not deliberately retained roots. Competitive sequence/set retention is not implemented and the command rejects those selections.

## Dictionary diff experiment (#17)

From `products/ValueCollections`, run this opt-in probe outside normal CI.

```sh
dotnet build benchmarks/Immutive.ValueCollections.Benchmarks -c Release
DOTNET_TieredCompilation=0 dotnet benchmarks/Immutive.ValueCollections.Benchmarks/bin/Release/net10.0/Immutive.ValueCollections.Benchmarks.dll --dictionary-diff
```

The CSV compares a single persistent dictionary, 64 partitions scanned in full and the **same 64 partitions with shared roots skipped**. Compare the last two to isolate the benefit of skipping work. The flat constructor and partition builders also differ in construction cost. All modes recognize an identical snapshot. Only this experiment routes integer keys by unsigned comparer hash modulo partition count.

At 4,096 and 65,536 sequential keys, `same` keeps the original, `one`, `eight` and `spread` edit 64 values across 1, 8 or 64 partitions, `mixed` updates, deletes and inserts eight entries each, `dense` edits every value and `rebuilt` constructs the `one` target from independent input. After one warm-up, nine rounds rotate execution order. Each sample checks visited entries and ordered results against expected counts and a separate flat scan. Visits exclude root checks and lookup internals. Skipping helps only while untouched partitions stay shared.

Times in microseconds and current-thread allocations in bytes cover construction, batch update or rebuild, and sorted change materialization. The managed heap delta after forced GC holds both snapshots and the result. It excludes prepared inputs and native memory, can be noisy and does not measure peak use. Compare medians and ranges on the same host. The probe uses default integer equality. `DictionaryDiffExperiment` separately covers insertions, deletions, key/value representatives and rejection of mismatched comparer identities. No public diff API is implied.

## Outputs

`artifacts/benchmarks/` contains commit/worktree/runtime context, logs, discovered benchmark methods, separate `dry/` and `measurement/<profile>/` BDN reports, and `retained/` JSON samples with a combined `summary.json`. CI uploads these files even when a step fails and retains them for 30 days. Inspect the measured commit, runtime, hardware, input, operation units, BDN confidence interval, warnings, and allocation columns together. Use issue/PR links for conclusions and historical comparisons.

## Primary references

- [BenchmarkDotNet 0.15.8 release](https://benchmarkdotnet.org/changelog/v0.15.8.html) and [published package](https://www.nuget.org/packages/BenchmarkDotNet/0.15.8). The project pins this stable version.
- [Command-line arguments](https://benchmarkdotnet.org/articles/guides/console-args.html): `--list flat` and `--filter` support focused execution; use the executable's `--help` for the pinned version.
- [Setup and cleanup](https://benchmarkdotnet.org/articles/features/setup-and-cleanup.html): “forcing `UnrollFactor=1` and `InvocationCount=1`.” This is why first-use cases are batched and their short-iteration warnings matter.
- [Diagnosers](https://benchmarkdotnet.org/articles/configs/diagnosers.html): allocation measurement uses `GC.GetAllocatedBytesForCurrentThread`; allocated bytes differ from live retained storage.
- [GC.GetTotalMemory](https://learn.microsoft.com/en-us/dotnet/api/system.gc.gettotalmemory?view=net-10.0): “The heap size, in bytes, excluding fragmentation.” Its collection request does not guarantee reclamation of all inaccessible memory.
