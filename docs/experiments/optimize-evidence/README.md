[日本語](README.ja.md) · [Research #444](https://github.com/Immutive/Immutive/issues/444) · [Earlier comparison #440](https://github.com/Immutive/Immutive/blob/e019cea906d612b67625a7aa69898f3ec46cad00966bbaa615ee40f9d2c65479/docs/experiments/optimize-contracts/README.md)

# Does a price edit require reading the rate table again?

Set speed to 120 in the [existing factory editor](../../../examples/FactorySimulator/Editor.cs), then change electricity to 40 yen per kWh. The rates get rebuilt into a different array. If we can confirm a single price write from the last valid snapshot, comparing tables is unnecessary. Production stays at 52,800 units per day and electricity per unit becomes about 0.090909 yen.

## Try it

Tested with .NET SDK 10.0.405, runtime 10.0.16, Linux x64, Python 3 and NuGet restore. The first two lines create a local Japanese replay. Open replay.html to toggle five sources of information and step through the factory edits. Use `--edit` to try real values. Adapt or omit the CPU pinning as appropriate.

```bash
cd docs/experiments/optimize-evidence
python3 -B report.py results.txt replay.html
set -e
for p in Trials Composition
do
  dotnet build "$p" -c Release -m:1 -p:EnableSourceControlManagerQueries=false -p:EnableSourceLink=false
done
app=Trials/bin/Release/net10.0/Trials.dll
dotnet "$app" --edit speed=120 price=40 other=85 end=1080 price=bad speed=100 price=45 undo redo
dotnet "$app" --check
dotnet "$app" --retained > storage.txt
dotnet Composition/bin/Release/net10.0/Composition.dll > plan.txt
for i in 1 2
do
  DOTNET_TieredCompilation=0 taskset -c 1 dotnet "$app" > "run$i.txt"
done
cat run1.txt run2.txt plan.txt storage.txt > mine.txt
python3 -B report.py mine.txt mine.html
```

After `price=bad`, entering `speed=100` leaves 59,400 on screen. Correcting to `price=45` releases the pending speed too, giving 54,000. Inferring a price-only update from the last command would be wrong. Undo restores the held state.

## What the five products contribute

The [generator](Compiler/Observe.cs) connects existing declarations, expressions and edit sites to [runtime routines](Trials/Trial.cs). The experimental build setup and a session are required. There are no edits to product or example sources and no second dependency list to write. This is separate from the Optimize alpha.2 package.

| Evidence | Use in the factory |
|---|---|
| Immutability | Check the original draft and seven row declarations with the real analyzer. Bind an immutable input to the last successful result |
| StructuralView | Tie successful `EditField.Set`, session ownership, new snapshot, validation and calculation together. Compare reading the actual field ID each time with deriving it from the editor mapping at build time |
| ValueCollections | Reuse ValueArray and ValueDictionary on the last built factory. Look up each machine’s selected rate ID to detect irrelevant speed changes |
| Invariants | Identify the generated OperatingWindow factory and its rules. Use the actual TryCreate method after a shift edit. Check break containment separately |
| Purity | Analyze [two extracted rules and the minutes expression](Compiler/Inspect.cs). Mutable state and array controls must yield PURE001 and IMM001. The cost expression yields PURE002 and is recomputed in its original order |

We restricted the evidence in all 32 combinations after collection. For eight changes each to price, unused speed, shift end and active speed, the first two facts in the table enabled eight reuses of production capacity. The index raised this to 16, the time constraints and purity together to 24. Exact comparison found four. For the 32 price and speed changes from #440, identity found 12, exact comparison 24 (32 row pairs) and automatic 24 (zero pairs).

The separate [production batches](Composition/Production.cs) exercise compiled 32 actual source variants by changing attributes, collection type, quantity bounds and editor support. Of these, 28 scanned all rows, two used checked deltas and two could prove a safe sum. With all five, summing squared units required just eight patches across 32 edits. Changing only `row.Units` to `row.Station` reversed the count to 24. Run `Composition.dll --show` to inspect the generated code. A magnitude of 65,536 is safe even for int.MaxValue terms. At 65,537, nonnegativity still permits a checked addition preserving overflow and write order.

## Measurements and limits

[Raw data](results.txt). Times in µs per Editor.Set, including history, validation and preview. Plain and manual paths pay common dispatch costs. [Manual](Trials/Controls.cs) knows the edit target and business rules. Decisions and shift arithmetic are independent. Session handling, result cloning and array update routines are shared.

| Workload | Plain | Exact | Automatic | Manual |
|---|---:|---:|---:|---:|
| Original price and speed mix | 61.68 | 31.09 | 24.72 | 23.01 |
| Four edit types | 65.45 | 76.69 | 43.35 | 41.91 |
| Active speed only | 62.66 | 67.68 | 73.36 | 69.98 |
| Price after one speed edit, 4,096 rows | 10,453 | 2,169 | 411.58 | 363.24 |
| Same, copy array and touched row | — | — | 16.35 | 29.86 |
| Same, share array | — | — | 10.47 | 7.30 |

- Automatic still rebuilds the array and checks keys in StructuralView, allocating 117,524 B per operation for 4,096 rates. [Copy](Trials/Copy.cs) locates the single dirty row when speed changes and later creates a fresh array and touched row on price changes (37,484 B). Share allocates 4,644 B and requires that callers do not observe row or array identity.
- Reference slots in Working rate arrays across the current state and 80 undo entries occupied 2,654,208 B in 81 arrays for plain, automatic and copy paths. Sharing retained one array of 32,768 B. This excludes headers, row objects, factory indexes and other history. Each session caches one result and one projection.
- [Measurements](Trials/Bench.cs) rotate path order after warm-up, seven batches per process, two processes. Times are medians of 14 samples, allocations average the two median current-thread counts. Short paths repeat the same sequence. Initialization, the seed edit and rendering are excluded. Substantial noise precludes ranking similar implementations. RUN fields give case, mode, batch size, ns/op, B/op, reuse, row comparisons, specialized builds, digest and seven times.
- Generated factory code is 4,229 B excluding the runtime and existing generators. Rebuild Trials with `-p:Review=false -t:Rebuild` and use `--expect-raw` to verify withdrawal. Three files are version-pinned. Use one synchronous thread. Shift specialization requires a single line and shift. Reuse templates, supported expressions and validation shortcuts are application-specific. We do not infer purity of arbitrary code or guarantee a speedup.
- [Regression checks](Trials/CheckCases.cs) reproduce an unrelated calculation replacing the index and yielding 225 instead of 135 kWh. The projection is now stored only on successful calculation of the expected input. The checks compare 548 transitions across ten paths, including held edits, corrections, history, reordering, paste, external updates and result mutation. Next, pass change and ordering information directly from the editor to preserve fresh identities for multiple dirty rows.

After building dependencies in a separate directory, rebuilding only Trials with `--no-restore -t:Rebuild -p:BuildProjectReferences=false` took 21.09 s with reviewed inputs withheld and 24.63 s with them supplied. One run per condition cannot isolate generator overhead.
