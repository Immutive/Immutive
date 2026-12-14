# Development

Use the .NET SDK selected by `global.json`, Python 3.10 or later, and Git. Start with [AGENTS.md](https://github.com/Immutive/ValueCollections/blob/main/AGENTS.md) for product and contribution rules.

## Validate a change

From the repository root, run:

```bash
python3 eng/validate.py
```

On Windows, `py -3 eng/validate.py` runs the same entry point when Python is installed through the Windows launcher.

The command checks repository metadata, warning policy, local documentation links, and the shared QuickStart in both READMEs. It then restores, builds, tests, packs, inspects package assets and generated Source Link mappings, and compiles and runs an isolated package consumer. A separate negative consumer must fail with `VC001` and no unrelated diagnostic. The package consumer uses a fresh package cache and the package just built, rather than project references.

Failures identify the step and preserve a summary in `artifacts/verification.json`. Test results are written under `artifacts/test-results`; development packages are written under `artifacts`. CI runs the same command and retains these artifacts for seven days.

Useful focused checks:

```bash
python3 eng/validate.py --check
python3 eng/validate.py --package-only
dotnet run --project examples/QuickStart -c Release
dotnet test tests/Immutive.ValueCollections.Tests -c Release --filter FullyQualifiedName~StandardInterface
```

`--check` performs static repository checks only. `--package-only` requires a package matching the current version and Release build outputs to have already been built; it still validates repository documentation and the packed consumer. When a Git commit is available, the package metadata and generated Source Link mappings must identify that commit in this repository. The report records commit mapping as unverified when there is no Git commit.

Both SHA-1 and SHA-256 Git object formats are supported. The build sets this repository's Source Link mapping with the full 64-character commit ID for SHA-256 and uses the SDK's standard provider for SHA-1.

For an environment with a deliberate restore configuration, pass `--nuget-config path/to/nuget.config`. The repository's dependencies must be available from that configuration or the existing NuGet cache. The isolated consumer always restores from the local `artifacts` feed.

## Compatibility and coverage

There is no implicit released-package baseline. To compare against an independently selected release of this package, run:

```bash
python3 eng/validate.py --baseline path/to/Immutive.ValueCollections.previous.nupkg
```

The pinned API compatibility tool is restored only for this explicit comparison. The baseline must have a different package version; a self-comparison is rejected. API compatibility checks do not replace consumer compilation, overload-resolution tests, or behavioral contract tests.

When the test project contains the `coverlet.collector` package, the full validation command collects line and branch coverage through the XPlat Code Coverage collector. Otherwise, the report records coverage as not configured. A passing test run alone must not be described as 100% coverage.

## Performance measurements

The default solution builds QuickStart and the dependency-free benchmark project. The verification command does not execute performance measurements. Run the lightweight measurements when relevant:

```bash
dotnet run --project benchmarks/Immutive.ValueCollections.Benchmarks -c Release
```

The separate BenchmarkDotNet project restores its own benchmark dependency and is outside the default solution and CI checks. Select the affected cases for a focused measurement, for example:

```bash
dotnet run --project benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release -- --filter '*SequenceBenchmarks.Index*'
```

Record the commit, runtime, machine, workload, and allocation results with performance conclusions. Measurements do not replace the documented complexity contracts or correctness tests.

## Keep the harness useful

Use focused tests while editing, then run the complete verification command. Prefer contract tests shared across storage implementations, deterministic reference models, and small exhaustive cases. Add property or mutation checks for specific remaining risks; run expensive performance or mutation work when relevant code changes.

Improve a harness step when an actual failure, missed defect, confusing instruction, or repeated cost identifies a need. Keep commands reproducible and failure output actionable. Do not add separate tracking frameworks or duplicate policy documents.

Committed documentation describes the implementation at that commit. Update both language versions, XML comments, and executable examples with code changes. Record design rationale, alternatives, and work history in issues and pull requests. Link only the context needed to understand the current contract.

## Packages

CI creates development artifacts and does not publish them. Package licensing and the release destination must be selected before registry publication. The current work is tracked in [the migration issue](https://github.com/Immutive/ValueCollections/issues/7).
