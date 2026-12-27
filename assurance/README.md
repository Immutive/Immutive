# Candidate quality reports

[日本語](README.ja.md)

This trial covers E0, E1, E4 and E6 of the [organization’s quality plan](https://github.com/Immutive/Immutive/issues/39). It checks the eight existing packages and the Immutability candidate. Product checks, published reports and release approvals remain in effect.

## Reproduce the reports

Run from the repository root. Use a new directory. Skip the integration build when checking an existing local feed. Keep the exact original bytes to repeat a hash comparison.

```sh
work=$(mktemp -d)
python3 eng/integrate.py --feed "$work/feed"
python3 assurance/report.py build --feed "$work/feed" --out "$work/quality" --commit "$(git rev-parse HEAD)"
python3 assurance/report.py verify --feed "$work/feed" --out "$work/quality" --commit "$(git rev-parse HEAD)"
python3 -m unittest discover -s assurance -v
```

Open `quality/index.html` or `quality/index.json`. Each package has `<ID>/<version>/candidate/<commit>/index.html` and `report.json`. No upload or promotion. Tests use synthetic archives.

## Read the evidence

- The [product registry](../eng/products.json) and [check routing](../eng/route.py) define the expected packages. Verify the file set, package IDs, versions, repository, commit, dependencies and DLL headers. Reports record the license, DLLs, dependencies, sizes and SHA-256 hashes. A DLL header alone cannot establish runtime compatibility.
- [Profiles](profiles.json) list each package’s test sources, contract and limitations. Contracts, coverage, performance, compatibility and adoption cost stay `unverified` until execution evidence is available. Generator and analyzer assessments, device tests and performance trends still require separate review. Post-publication signature checks are `not-applicable` before publication.
- [Historical evidence](history.json) describes different builds. The ValueCollections 1.0.2 digest identifies the GitHub Release attachment. The signed NuGet archive has its own digest. The Invariants and Immutability records describe candidates. Reusing a version number never transfers results to another build.
- `verify` regenerates every file from the feed and the same revision’s reviewed definitions. It detects missing, extra or changed bytes. It does not fetch historical links. Check the distribution endpoint, signatures and links from the package after approval.

The [package reader](inventory.py) checks the same fields during generation, preparation, handoff and individual `candidate-v1` reads. It reads the nupkg size in bytes, the license expression in the nuspec, and the paths of bundled DLLs. Dependencies include external packages. Each distinct pair of ID and version requirement appears once across target frameworks. For example, if the nuspec specifies `[1.0,2.0)`, a report that says `1.0` fails verification. These checks do not establish the version actually restored or license compliance.

The [candidate checks](../eng/release_route.py) verify three locations during preparation, handoff and individual `candidate-v1` reads. The `report` path must be `<ID>/<version>/candidate/<full commit>/index.html`. The `json` path must point to `report.json` in that directory. The `reproduction` URL must point to this repository’s `assurance/README.md` at that commit. A link to `main` fails even if the JSON digest matches. These checks compare the recorded locations offline. A release bundle’s `quality/<ID>.json` can be read without the HTML files. The checks do not establish that the reports are online or that the links work.

## Check references for a new candidate

The [profile reader](profiles.py) requires one profile per package ID, a directory within its product, and nonempty scope and limitations. Preparation and handoff compare each candidate’s `reference_source`, `scope` and `pending` with the definitions at the same commit. Substituting another package’s values fails even with a rebuilt manifest and matching digests.

When changing a reference, review the [package-to-example mapping](../eng/test_release_route.py) against actual usage and run `python3 -B -m unittest eng.test_release_route`. This test catches a reference to another directory within the same product. WinForms and WPF share DesktopPlayground. Editing uses EditingDomain indirectly. These references cannot establish whether the tests ran or passed.

## Read one pinned input

The E1 trial reader keeps a package inventory separate from recorded measurements, even though both existing formats say `schema: 1`. Choose the input kind explicitly; the package’s `stage: candidate` also cannot distinguish them.

For an earlier candidate, the reader checks the reference format and pinned commit and displays the original scope and limitations. The directory and profile may have changed in the current checkout.

| Kind | Input | Evaluation scope |
|---|---|---|
| `candidate-v1` | One package’s current `report.json`, or its release bundle’s `quality/<ID>.json` | Nine IDs across four products; package identity, assemblies and dependencies. Contracts, coverage, performance, compatibility and adoption cost remain `unverified`. An included Immutability diagnostic record is checked separately against its SDK/case matrix. |
| `measured-source-v1` | Original measurement JSON accepted by [the unchanged v1 implementation](v1/README.md) | ValueCollections or Invariants only; required checks and measurements follow that implementation’s product rules. |
| `measured-report-v1` | The corresponding generated `quality.json` | The same legacy scope, including its generated stage and package size. |

From the repository root, set `SOURCE` to the retained JSON and `PACKAGE` to its original nupkg. Set `PACKAGE_ID`, `PACKAGE_VERSION`, `COMMIT` (full hash) and `JSON_SHA256` from independently retained, reviewed records. A bundle’s previously verified `release.json` records each quality JSON digest in `quality`; the reader does not establish that manifest’s authenticity. Recomputing a pin from the file currently being checked does not detect prior tampering.

```sh
python3 -B assurance/evidence.py candidate-v1 \
  --source "$SOURCE" --source-sha256 "$JSON_SHA256" --package "$PACKAGE" \
  --id "$PACKAGE_ID" --version "$PACKAGE_VERSION" --commit "$COMMIT"
python3 -B -m unittest discover -s assurance -v
python3 -B -m unittest discover -s assurance/v1 -v
python3 -B -m unittest discover -s eng
```

On Windows, the default sandbox temporary path can exceed the path limit when a test creates a report. Before running tests in PowerShell, select a short writable temporary directory, for example:

```powershell
New-Item -ItemType Directory -Force artifacts/tmp | Out-Null
$env:TEMP = (Resolve-Path artifacts/tmp).Path
$env:TMP = $env:TEMP
$env:PYTHONUTF8 = '1'
```

The command prints JSON to standard output. For a legacy input, replace only the kind with the matching name above and use that input’s pins and package. Python callers can use `assurance.evidence.read(kind, source_path, package_path, (id, version, commit), json_sha256)`; paths are `pathlib.Path` objects. Wrong kinds, identity mismatches, changed bytes, missing required measurements and unsupported result claims are rejected. Synthetic tests use the same package for all three kinds and check that existing inputs and generated output bytes stay unchanged.

Add `--format en` or `--format ja` to the same command for a UTF-8 plain-text view. The default (or `--format json`) keeps the JSON output unchanged. Both languages distinguish candidate inventories from legacy measurements, identify the package/version/commit, and show explicit `not-applicable` evaluations separately from `unverified`. Empty coverage is “not measured”. Recorded counts are covered/total for lines and branches. Metrics retain their values and units, with environment, limitations, and notices that tests were not rerun and publication was not verified. Source text is quoted and control characters are escaped. This view creates no stored report.

The returned view separates `input` kind and schema, `package` identity, `evaluations` (`id`, `result`, `evidence`), and `measurements` (original coverage counts, metrics with units, and optional package diagnostics). `context` retains the environment and limitations. Missing candidate measurements stay empty; they never become passes. Legacy measured values do not imply a new coverage or performance judgment. `execution_replayed` and `publication_verified` are always false, and there is no overall pass. The reader compares bytes and recorded results; it does not rerun recorded tests, follow evidence links, verify signatures or validate a complete release unit. Package validation uses a temporary copy that is removed automatically.

This view is an in-memory/standard-output inspection aid, not a new stored report format. Legacy v1 code, distributed artifacts and release approval requirements are unchanged. E1 follow-up work still includes separating product-specific evaluation rules, new failure/remeasurement/approved-exception formats, collectors, richer rendering, post-publication verification and historical URL expansion. A rejected claim is not stored as a new failed measurement. None of those capabilities is implied by successfully reading an existing input.
