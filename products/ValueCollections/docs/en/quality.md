# Quality by version

[日本語](../ja/quality.md) · [Supported environments](compatibility.md) · [Benchmarks](benchmarks.md)

Open the [1.1.3 quality report](https://immutive.github.io/Immutive/reports/#Immutive.ValueCollections-1.1.3) for the package inventory and the checks it covers. Download the package, `Immutive.ValueCollections.json` and `release.json` from the [same release](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.1.3). Check the package and JSON hashes against the `sha256` and `quality` entries in `release.json`, respectively. The JSON describes the candidate that was checked before publication. See the [release process](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md) for the checks on the published files.

## Earlier records

Version 1.0.2 is deprecated. The following records and instructions apply to older packages and the original quality archive format.

- [Release evidence for 1.0.2](../quality/1.0.2.md) lists test counts, line and branch coverage and the public-feed check. Releases through 1.0.2 have no quality archive.
- When a release includes `quality.zip`, extract it and open `index.html` for checks, measurements, scope and baseline. The `candidate` stage in `quality.json` records when the package was tested. The release manifest and checksums bind that record to the shipped package. A PR artifact alone cannot establish publication.
- NuGet.org signing can change the archive. Public-feed verification checks ownership, signatures, contents apart from signing, Source Link and an isolated consumer separately.

## Reading the measurements

The probe copies 4,096 integers into an independent snapshot on Linux x64 in Release mode. The 16,384-byte payload excludes allocation overhead. The paired time ratio is the median of ValueArray time divided by ImmutableArray.CreateRange time for each pair. Lower is faster. The result covers one operation and input size.

In `quality.zip`, `policy.json` defines the measurement profile and thresholds. The comparison uses the latest reviewed entry in `baseline.json` with a matching profile and environment. Any increase in allocation or an increase in the paired ratio over 15% calls for remeasurement. The timing threshold is advisory. No matching baseline means no comparison. Missing required measurements, identity mismatches and violations of approved limits fail verification.

## Verifying a download

When verifying from `products/ValueCollections/` in the monorepo, include `assurance/v1/` from the same commit. The product CLI `eng/quality/report.py` uses this shared engine. Version 1 accepts run URLs from the original ValueCollections repository only. Use the default `local` for monorepo replays. Never assign a legacy URL to a new run.

Save all assets from one trusted release in the same directory. From the corresponding source checkout, verify the checksums and, for versions with `quality.zip`, verify the report against the package.

```sh
(cd download && sha256sum --check SHA256SUMS)
PYTHONPATH=eng python3 -c 'from pathlib import Path; from release import read_candidate; print(read_candidate(Path("download"), require_quality=True)[0])'
```

The archive includes `reproduce.md` and the five raw pairs in `paired-samples.json`. Use the recorded commit for reproduction. A new build may produce a different archive.
