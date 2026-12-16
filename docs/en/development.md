# Development

Use the .NET SDK selected by `global.json`, Python 3.10 or later, and Git. Start with [AGENTS.md](https://github.com/Immutive/ValueCollections/blob/main/AGENTS.md) for product and contribution rules.

## Validate a change

From the repository root, run:

```bash
python3 eng/validate.py
```

On Windows, `py -3 eng/validate.py` runs the same entry point when Python is installed through the Windows launcher.

The command checks repository metadata, warning and coverage configuration, local documentation links, and the shared QuickStart in both READMEs. It also runs the fast Python regression checks for the verification harness. It then restores, builds, tests with coverage, packs, inspects package assets and generated Source Link mappings, and compiles and runs an isolated package consumer. Every negative analyzer probe file must report `VC001`, with no diagnostic in valid examples and no unrelated compiler error. The same probes run in the modern and minimum-host consumers. The package consumer uses a fresh package cache and the package just built, rather than project references.

Failures identify the step and preserve a summary in `artifacts/verification.json`. Each test run has a fresh directory under `artifacts/test-results`. Coverage summaries and development packages are written under `artifacts`. CI runs the same command, shows coverage and uncovered areas in the job summary, and retains these artifacts for seven days.

Useful focused checks:

```bash
python3 eng/validate.py --check
python3 eng/validate.py --package-only
dotnet run --project examples/QuickStart -c Release
dotnet test tests/Immutive.ValueCollections.Tests -c Release --filter FullyQualifiedName~StandardInterface
dotnet test tests/Immutive.ValueCollections.Tests -c Release --filter FullyQualifiedName~ComplexityRegressionTests
```

The complexity regression tests inspect hash arguments to detect unnecessary full set copies. On modern .NET they also compare warmed, same-thread allocation for compatible Deque conversions at 16 and 1024 elements. This bounded comparison allows a constant-size wrapper; it does not fix reference identity, exact byte counts, or elapsed time. Reassess the sample conditions when deliberately changing the allocation strategy.

`--check` performs repository checks and the fast Python harness checks without invoking .NET. `--package-only` requires a package matching the current version and Release build outputs to have already been built; it still validates repository documentation and the packed consumer. Neither mode measures product coverage. When a Git commit is available, the package metadata and generated Source Link mappings must identify that commit in this repository. The report records commit mapping as unverified when there is no Git commit.

Both SHA-1 and SHA-256 Git object formats are supported. The build sets this repository's Source Link mapping with the full 64-character commit ID for SHA-256 and uses the SDK's standard provider for SHA-1.

For an environment with a deliberate restore configuration, pass `--nuget-config path/to/nuget.config`. The repository's dependencies must be available from that configuration or the existing NuGet cache. The isolated consumer always restores from the local `artifacts` feed.

## Compatibility

The runtime package targets `netstandard2.0` and `net10.0`. Normal CI verifies the modern asset first, then passes the same NuGet archive to a Windows job for shared Framework contract tests, a Framework consumer, and the minimum supported analyzer host. The 4.7.2 consumer is compiled against its reference assemblies; net48 runtime checks use the Windows runner's installed Framework 4.8 or newer. See [supported environments](compatibility.md) for the distinction between runtime, consumer compiler, and the SDK used to build this repository.

To repeat the Framework checks on Windows, install the SDK from `global.json`, SDK `8.0.100`, and .NET Framework 4.8 or newer. Place the already verified package in `artifacts` in a checkout of the same commit, then run `py -3 eng/validate.py --legacy`. This mode restores isolated consumers without rebuilding the product and writes `artifacts/legacy-verification.json` and Framework test results.

CI explicitly compares version `1.0.0-rc.1` to the checksum-verified `0.1.0-alpha.1` GitHub Release. Local validation has no implicit baseline. To compare against an independently selected release of this package, run:

```bash
python3 eng/validate.py --baseline path/to/Immutive.ValueCollections.previous.nupkg
```

The pinned API compatibility tool is restored only for this explicit comparison. The baseline must have a different package version; a self-comparison is rejected. API compatibility checks do not replace consumer compilation, overload-resolution tests, or behavioral contract tests.

## Coverage

Full validation collects line and branch coverage with the pinned `coverlet.collector` package through VSTest and [eng/coverage.runsettings](https://github.com/Immutive/ValueCollections/blob/main/eng/coverage.runsettings). The test SDK and collector versions are recorded with the SDK version and measurement settings. The collector uses VSTest data collectors; it does not use Microsoft Testing Platform. See the [Coverlet integration guide](https://github.com/coverlet-coverage/coverlet/blob/v10.1.1/Documentation/VSTestIntegration.md).

The following scopes are reported independently:

Runtime coverage is measured on the `net10.0` asset. The Framework job executes the portable asset's contracts separately; its results do not imply line or branch coverage of every target framework.

| Scope | Assembly | Sources |
| --- | --- | --- |
| Runtime | `Immutive.ValueCollections` | `src/Immutive.ValueCollections` |
| Analyzer | `Immutive.ValueCollections.Analyzers` | `src/Immutive.ValueCollections.Analyzers` |

`artifacts/coverage-summary.json` contains exact covered/total counts, per-file results, uncovered class/method/line locations, and incomplete branch counts. `artifacts/coverage-summary.md` provides the readable summary. The original Cobertura report and TRX remain under the current test run directory. Missing or empty product measurements, unexpected assemblies, malformed branch data, and differences between detailed counts and Cobertura totals fail validation.

VSTest can attach byte-identical copies of the same Cobertura report. The harness counts those copies once and records every attachment path and the content's SHA-256. Different report contents fail validation rather than being implicitly merged. When tests fail but coverage is available, the report is marked as diagnostic, the test failure remains the final outcome, and the report is rejected as a future baseline.

No handwritten product files or auto-properties are excluded, and there are no additional attribute filters. Any measured generated source under `obj` appears in a separate section; it does not raise the handwritten scores. Files without reported sequence points are listed for review, including declaration-only files. Counts follow Coverlet's method/line entries, so multiple methods on a single source line remain distinct. A zero denominator is reported as `n/a`, and incomplete results never round up to 100% in the displayed summary.

Coverlet's instrumentation does not count every compiler-generated instruction. In particular, [Coverlet 10.1.1 omits unreachable branches](https://github.com/coverlet-coverage/coverlet/releases/tag/v10.1.1). These tool semantics are recorded with the report. Coverage describes execution of instrumented code; it does not prove that all public contracts are correct.

The goal is 100% of measured handwritten lines and branches in each assembly. Without an explicit baseline, full validation requires valid measurements and reports all gaps; it does not impose an invented numerical floor. To enforce a measured baseline, save a reviewed `coverage-summary.json` separately and run:

```bash
python3 eng/validate.py --coverage-baseline path/to/reviewed-coverage-summary.json
```

Each assembly's line and branch coverage ratio must not decrease. Comparison uses exact counts, not rounded percentages and accepts only baselines from passing test runs. A baseline collected with different tool versions, SDK, target framework, build configuration, or coverage settings requires review and a new measurement. The current output file cannot serve as its own baseline.

## Builder model properties

The test projects pin `FsCheck.Xunit` and run the same builder properties on .NET 10 and the packed portable asset on Framework. These tests generate bounded operation sequences and compare each step with independent BCL models. They retain earlier snapshots and recheck their contents, comparison policies, and cached hashes after later edits. The product's immutable operations are not the reference model for these properties.

Run the properties alone with:

```bash
dotnet test tests/Immutive.ValueCollections.Tests -c Release --filter FullyQualifiedName~ModelProperties
```

Each property specifies its case count, size bound, and replay seed. Integer arrays generate and shrink both the operation sequence and its arguments; small value domains exercise duplicates, removals, comparison policies, and empty transitions. The xUnit result counts properties, not generated cases or individual operations. The bounds keep normal and mutation runs reproducible without an unbounded self-insertion workload.

On failure, retain FsCheck's seed, shrunk arguments, failing operation, target framework, and commit in the issue or PR. Add a focused regression for a confirmed defect. To explore another sequence distribution, change the property's `Replay` seed locally; use the seed printed in a failure to repeat that run. See the [FsCheck runner guide](https://fscheck.github.io/FsCheck/RunningTests.html) for replay and shrinking.

## Focused mutation checks

Fixed-seed reference models and small exhaustive cases cover the collection contracts. Branching histories recheck retained snapshots and their public views; single-pass inputs, builder self-inputs, independent comparison policies, and concurrent first hashes exercise additional invariants. Use the focused mutation workflow to evaluate whether assertions detect changes in custom list operations, lookup operations, sorting validation, value equality, ordered storage, hash caching, builders, and persistent sets:

```bash
dotnet tool restore
cd tests/Immutive.ValueCollections.Tests
dotnet stryker --config-file stryker-config.json --output ../../artifacts/mutation
```

The configuration limits mutation to nine product files, including `Builders.cs`, `SpecializedBuilders.cs`, and `ValueSet.cs`, uses per-test coverage, and runs with two workers. Related pull requests run this workflow, and it can also be started manually. The normal verification command does not run mutation testing. There is no mutation-score pass threshold. Review survivors and distinguish killed, survived, uncovered, timed-out, and invalid mutants in the reports; do not label every non-survivor as a detected defect. Hash-algorithm changes can preserve equality laws while changing collision distribution, so do not invent exact hash values as a public contract merely to kill those mutants. Reports stay in local/CI artifacts and are not uploaded to a dashboard.

The `break-on-initial-test-failure` option stops mutation testing if any initial test fails.

## Performance measurements

The default solution builds QuickStart and the dependency-free semantic smoke project. It does not execute performance measurements. Run the smoke checks when relevant:

```bash
dotnet run --project benchmarks/Immutive.ValueCollections.Benchmarks -c Release -- --smoke
```

The separate BenchmarkDotNet project restores its own dependency and is outside the default solution and normal CI verification. Retained snapshots are measured separately and reported as JSON. See the [benchmark guide](https://github.com/Immutive/ValueCollections/blob/main/benchmarks/README.md) for the operation matrix, comparers, invocation filters, and interpretation of each result.

Record the commit, runtime, machine, workload, and allocation results with performance conclusions. Measurements do not replace the documented complexity contracts or correctness tests.

## Keep the harness useful

Use focused tests while editing, then run the complete verification command. Prefer contract tests shared across storage implementations, deterministic reference models, and small exhaustive cases. Add property or mutation checks for specific remaining risks; run expensive performance or mutation work when relevant code changes.

Improve a harness step when an actual failure, missed defect, confusing instruction, or repeated cost identifies a need. Keep commands reproducible and failure output actionable. Do not add separate tracking frameworks or duplicate policy documents.

Committed documentation describes the implementation at that commit. Update both language versions, XML comments, and executable examples with code changes. Record design rationale, alternatives, and work history in issues and pull requests. Link only the context needed to understand the current contract.

## Packages

The package uses Apache-2.0 and includes `LICENSE` and `NOTICE`. Normal CI retains development packages and prepares a release candidate without publication. A matching version tag runs the [release workflow](releasing.md) and distributes the validated archive as a GitHub Release asset. The current work is tracked in [the migration issue](https://github.com/Immutive/ValueCollections/issues/7).

## Publication evidence

Run `python3 eng/check_publication_evidence.py --write` to regenerate the 114 comparison rows in both languages from the reviewed CSV. Review focused/retained measurements and the measured commit/run, then update checksums in `docs/publication-evidence.json`. Normal validation verifies tables, required CSV cases and fingerprints. Stable release preflight also compares committed performance inputs with the verified measurement reference (version-only changes are allowed). Semantic API, complexity, XML and skill review remains a release checklist item.
