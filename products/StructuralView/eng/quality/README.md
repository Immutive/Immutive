# Invariants quality reports

[日本語](README.ja.md) · [Development version](https://immutive.github.io/Immutive/StructuralView/next/invariants/#quality) · [Distribution](../../docs/distribution.md)

Select the exact version on the site. The report measures the package before signing. A development build never supplies evidence for a release. Versioned Pages checks the release digest and NuGet signature, owner and contents before rendering a release record. Release approval remains separate.

## Repeat

From a clean checkout with Python 3.10+, the SDK in global.json and the .NET 10 SDK, run these commands. On a PR use the checked-out merge commit. The isolated coverage run restores coverlet.console 6.0.4 from nuget.org. A successful PR retains the input, samples, package, reports and static site in `artifacts/quality/invariants` for seven days.

For next, follow the report’s CI link to the `invariants-quality-next` artifact in Versioned Pages. The original package stays available for seven days. After that, only the static evidence remains. The release record includes all 24 pairs, whose summaries are rechecked before publication.

```sh
python3 -m unittest discover -s eng/quality -v
python3 eng/dev.py check invariants-quality
```

For release packaging, use the tag checkout and add `--feed DIR` to the second command. DIR must contain the verified nupkg with the exact tag version. The workflow attaches `Immutive.Invariants.VERSION.quality.json` with the report, comparison, run and reproduction guide. Record both checksum lines in the release notes. The NuGet preflight rebuilds the record from the tagged policy, history and original package and rejects any mismatch.

To verify a downloaded report, save the files from its directory, including `quality.json`, `quality.md` and `source.json`, and set VERSION and SHA independently from the run or tag. Use the exact GitHub package, never a new pack or the signed NuGet file. No measurements are rerun. Set ROOT to the checkout directory.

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
