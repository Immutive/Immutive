[日本語](README.ja.md)

# Reusing results after edits in real applications

[Study #464](https://github.com/Immutive/Immutive/issues/464) compares unchanged apps from [this revision of main](https://github.com/Immutive/Immutive/tree/c708e0e6abc4820ae434fae2c8305ed5c0670f538edac3cfe6b9925513ba56f5) with the same apps referencing a local Optimize package. Checks ran in Release on Linux x64 with SDK 10.0.405 and runtime 10.0.16.

## Replay the earlier prototypes

The [pinned commands and records](README.ja.md#旧試作を再現する) cover the two alpha packages, all five projects from #440 and the editor and compiler experiments from #444. The package tests passed, including replacement of a referenced DLL. Math.NET 5.0.0 reused LU decompositions and interpolation results 36 times with 18 builds. The managed backend, input ownership and a single thread were assumptions of the trial.

The old editor reused 24 of 32 results with zero rate-table comparisons. Its checks passed across 548 transitions and ten routes. Correcting an invalid price can also activate a pending speed change. A different factory must never supply an index for this edit. Sharing arrays reduced the current and historical rate tables from 81 to one but changed observable reference identity. Updating the factory sources to the indexed model from #452 made the prototype withdraw.

### When safe reuse costs more

With new matrix coefficients every time, #440 previously measured 172.25 µs for the normal solve and 185.68 µs for the prototype. These earlier measurements and the five-product inference experiments apply only to the prototypes.

## Replay the applications

Run from the repository root with the fixed revision available. The optional package argument also runs the dispatch example. Use a fresh `NUGET_PACKAGES` directory if a different build has the same version. The driver checks the restored package digest, prints build times and counts generated sources.

```bash
cd docs/experiments/optimize-apps
python3 -B apps.py
python3 -B apps.py /path/to/Immutive.Optimize.0.2.0-beta.1.nupkg
```

### Scope

Both the baseline and initial beta build passed 2,220 checks across FactorySimulator, ConfigurationEditor and BusinessDataManagement. All three generated zero Optimize files and their application DLL sizes were unchanged. The factory uses decimal calculations across tables, configuration uses a small immutable array of reference-type rows, and the catalogue already accumulates totals while filtering an array. No UI speedup was measured. Concurrent builds and shared dependencies preclude comparing the individual build durations.

### Working with all five products

The [dispatch example](Five/Program.cs) keeps the last valid total during invalid input. Correcting the number of boxes also applies the pending quantity per box. Undo restores the rejected draft and redo restores the corrected order. StructuralView manages the draft, Invariants enforces the capacity limit, Immutability checks the data and Purity checks the rule.

```csharp
var revised = initial.SetItem(42, new DailyLoad(fixedOrder.Boxes * fixedOrder.PerBox));
static int Total(ValueList<DailyLoad> days) => days.Sum(day => day.Units);
```

The 256-day total changed from 2,560 to 2,574 and then to 2,573 after two further edits. The driver checked two scans, one hit, one incremental update and one bypass for a small input. Optimize used the concrete ValueList, verified single edit and integer read. The other products enforced their own contracts.

### Compiler regressions found in review

The first local candidate failed on explicitly typed `Min<Line, int>` and `Max<Line, int>` calls (CS9177) and duplicate source files with file-local classes (CS9233). Both compiled with generation disabled. The [full record](README.ja.md#独立レビューで見つけた導入時の反例) includes minimal reproductions.

### Retesting the fixes

[After #468](https://github.com/Immutive/Immutive/tree/e8fac8d1d176239be5a54808ffcdef26114244f0ca1c83d7a82d3c198e4a07f7), the editor determines the scope of a partial update separately for the committed snapshot and the draft. Use the same directory as above. Omit `--ref` to replay the original revision.

```bash
ref=e8fac8d1d176239be5a54808ffcdef26114244f0ca1c83d7a82d3c198e4a07f7
python3 -B apps.py --ref "$ref" /path/to/Immutive.Optimize.0.2.0-beta.1.nupkg
python3 -B apps.py --ref "$ref"
```

The revised local 0.2.0-beta.1 build (39,471 B, SHA-512 `a85f523a4d3ec8b8cfe424475704edeee45d00fb26baf63a17dae11b37d2fa364e91488e9f8593f004996e8daa99cdd336280f544d9325cf4a46d6c955101839`) compiled both counterexamples together. Explain mode showed that both ambiguous cases were skipped and other Sum calls were intercepted. All eight outputs matched the run with generation disabled.

The baseline and the revised package each passed 2,232 checks across three applications. Optimize generated no files in these apps, and their application DLL sizes were unchanged. This includes 12 additional factory checks for committed and draft subtrees. The dispatch example still reported two scans, one hit, one update and one bypass. It generated one 2,745 B file and built a 25,600 B application DLL.

### After integration

[The first integrated revision](https://github.com/Immutive/Immutive/tree/b8801fdad5cbcfb848454f551186fac9c62ecd90864b6202b657bdcd737bf7e7) includes the catalogue changes from #469 and the analyzers from #460. Use this revision as `ref` with the commands above, and build the package from [the #476 change](https://github.com/Immutive/Immutive/commit/fdaf59dde527e1edfa5fb2488c9f544e168bd67d37f11a3216338be8c8791f5b) (tested SHA-256 `352970f50f27b59247eab83855075b896ac64c614a76762410897607f05bf8f1`). Each configuration passed 598 factory, 124 configuration and 1,525 catalogue checks, 2,247 total. The application DLLs measured 287,232, 159,744 and 185,856 bytes respectively in both configurations. The catalogue gained 15 checks. No Optimize source was generated in any of these applications. Dispatch still generated one 2,745-byte file with a 25,600-byte application DLL, two scans, one hit, one update and one bypass. The [billing example](https://github.com/Immutive/Immutive/issues/478) measures operation latency separately.
