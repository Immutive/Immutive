# Releasing packages

[日本語](../ja/releasing.md) · [Development](development.md) · [Install a package](package.md)

## Release inputs

The release workflow is [release.yml](https://github.com/Immutive/ValueCollections/blob/main/.github/workflows/release.yml). A pushed tag named `v` followed by the package version starts publication. The tag must exactly match `Version` in `Directory.Build.props`. Stable and prerelease versions use the same verification path; a version with a prerelease suffix creates a prerelease.

The release uses Apache-2.0 and includes `LICENSE` and `NOTICE`. Its package metadata, Source Link, and release manifest identify the tagged commit. Do not change a version tag after publication.

## Verification and dry runs

Pull requests run the normal Linux verification, Windows .NET Framework checks against the same archive, and release preparation. The resulting release-candidate artifact contains the verified NuGet package, checksums, and manifest. This preflight does not publish a GitHub Release.

The release workflow also offers a manual `workflow_dispatch` dry run. It uses the selected commit and the package version in that commit, and stops after preparing the candidate. Review its workflow results and artifact before creating a version tag.

## Publish

1. Update `Version` in `Directory.Build.props` through a reviewed change and merge it to `main` after CI succeeds.
2. Select the verified main commit whose version will be released.
3. Create and push its matching version tag. For a commit with version `0.1.0-alpha.1`, replace `VERIFIED_MAIN_COMMIT` below with that commit ID:

```bash
git tag v0.1.0-alpha.1 VERIFIED_MAIN_COMMIT
git push origin refs/tags/v0.1.0-alpha.1
```

4. The workflow verifies the tagged source, prepares the candidate, and attaches its assets to the GitHub Release. Check the run and the published assets.

The publication job uses the repository's short-lived `GITHUB_TOKEN`. It requires no NuGet API key or personal access token. Read permissions are used for verification; release publication receives `contents: write`.

## Repeat an interrupted publication

Re-running the tag workflow is allowed when the existing release and assets match the intended commit and bytes. Assets with different contents are not silently replaced. Investigate the mismatch and release a new version when the package needs to change.

`SHA256SUMS` lets a consumer verify downloaded assets. The release manifest records identity and provenance; checksums are not a separate publisher signature.
