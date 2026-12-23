# Candidate quality reports

[日本語](README.ja.md)

This trial covers E0, E4 and E6 of the [organization’s quality plan](https://github.com/Immutive/Immutive/issues/39). It checks the eight existing packages and the Immutability candidate. Product checks, published reports and release approvals remain in effect.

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
