# Invariants quality reports

[日本語](README.ja.md) · [Development version](https://immutive.github.io/Immutive/Invariants/next/#quality) · [Distribution](../../docs/distribution.md)

Review generated code size, build time and test scope. The SHA-256 identifies the exact unsigned package measured. Development results do not certify a release.

## Reproduce the measurements

Check out the monorepo including `assurance/v1/` at the target commit. The product CLI `eng/quality/report.py` uses this shared engine. Version 1 accepts run URLs from the original StructuralView repository only. Reproduce locally without GitHub Actions environment variables. Never assign a legacy URL to a monorepo run.

Run these commands in `products/StructuralView/`. Use Python 3.10 or later, the SDK in global.json and the .NET 10 SDK. Coverage collection restores coverlet.console 6.0.4 to a temporary directory.

```sh
python3 -m unittest discover -s eng/quality -v
python3 eng/dev.py check invariants-quality
```

Open `quality.md` and `timing.json` in `artifacts/quality/invariants/` after the run. The directory also contains the tested package and all 24 pairs of measurements with alternating execution order.

To measure a specific candidate, check out its tag and add `--feed DIR` to the second command. Use the verified package. The local `Immutive.Invariants.VERSION.quality.json` record does not confer release approval. Check the original and its digest using the [release procedure](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md).

To check an existing report without measuring again, run the following command in the directory containing `quality.json`, `quality.md`, `source.json` and the exact nupkg tested. Verify VERSION and SHA independently from the run or tag. Set ROOT to the absolute path of `products/StructuralView`.

```sh
python3 "$ROOT/eng/quality/report.py" verify source.json "Immutive.Invariants.$VERSION.nupkg" . \
  --id Immutive.Invariants --version "$VERSION" --commit "$SHA"
```

## Scope

- Standalone contracts run on .NET 10 and 11. Coverage counts only the matching runtime DLL per target. It excludes the analyzer, generator and emitted code. Do not add the two percentages together.
- The .NET 10 Release comparison uses 40 models with three integer properties and one rule. Both programs check the same valid, boundary and rejected cases. The control excludes the analyzer. IL is part of the consumer DLL. Generated factory files come from a separate build.
- Each build mode has six pairs with alternating order. Compare the median ratio per pair, excluding restore, edits, file emission and execution checks. Incremental cases keep files unchanged, rename a property on one model or change an unrelated enum. Absolute times and paired ratios measure this fixture, with no theoretical time guarantee. See `timing.json` for the samples.

## History

The initial [history](history.json) records verified development candidates from [attempt 3 of #276](https://github.com/Immutive/StructuralView/actions/runs/50813756543/attempts/3) and [#277](https://github.com/Immutive/StructuralView/actions/runs/50818103070).

For PRs changing Invariants, the fixture or the quality workflow, CI checks that the base history is a prefix of the new history. Review and commit the new site/history.json to eng/quality/history.json to accept a run. For a correction, append a new entry with `supersedes` pointing to the prior run URL and a nonempty `reason`. Keep the version and profile unchanged. For a changed fixture, change the profile. Do not replace existing entries.

The [comparison policy](policy.json) uses the latest accepted run matching the OS, CPU architecture, SDK, target and profile. Without a matching run the result is `no-baseline`. This applies to all three incremental cases introduced after the initial history. An increase in generated, DLL or IL bytes or a rise of more than 15% in a paired rebuild or incremental ratio requests review against the latest matching profile and environment. This provisional threshold triggers a new measurement. Missing required measurements or package mismatches fail validation. Timing alone does not block release.
