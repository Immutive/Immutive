# Releasing packages

[日本語](../ja/releasing.md) · [Development](development.md) · [Install a package](package.md)

## Release inputs

The release workflow is [release.yml](https://github.com/Immutive/ValueCollections/blob/main/.github/workflows/release.yml). Publication starts from a version tag push or a reviewed release request committed to `main`. The tag must be `v` followed by the exact `Version` in `Directory.Build.props`. Stable and prerelease versions use the same core verification path; stable versions additionally require fresh publication evidence; a version with a prerelease suffix creates a prerelease.

The release uses Apache-2.0 and includes `LICENSE` and `NOTICE`. Its package metadata, Source Link, and release manifest identify the tagged commit. Do not change a version tag after publication.

## Verification and dry runs

Pull requests run the normal Linux verification, Windows .NET Framework checks against the same archive, and release preparation. The resulting release-candidate artifact contains the verified NuGet package, checksums, and manifest. This preflight does not publish a GitHub Release.

The release workflow also offers a manual `workflow_dispatch` dry run. It uses the selected commit and the package version in that commit, and stops after preparing the candidate. Review its workflow results and artifact before creating a version tag.

## Publish with a version tag

1. Update `Version` in `Directory.Build.props` through a reviewed change and merge it to `main` after CI succeeds.
2. Select the verified main commit whose version will be released.
3. Create and push its matching version tag. For a commit with version `1.0.0-rc.1`, replace `VERIFIED_MAIN_COMMIT` below with that commit ID:

```bash
git tag v1.0.0-rc.1 VERIFIED_MAIN_COMMIT
git push origin refs/tags/v1.0.0-rc.1
```

4. The workflow verifies the tagged source, prepares the candidate, and attaches its assets to the GitHub Release. Check the run and the published assets.

The publication job uses the repository's short-lived `GITHUB_TOKEN`. It requires no NuGet API key or personal access token. Read permissions are used for verification; release publication receives `contents: write`.

## Publish with a reviewed main request

Add or update `.github/release-request.json` through a reviewed change. The file must contain exactly these fields, with the version matching `Directory.Build.props`:

```json
{
  "schema": 1,
  "version": "1.0.0-rc.1"
}
```

Merge the change to `main` after its PR checks succeed. The main push that changes this file starts the release workflow. **That main commit is the source of the package and version tag.** The workflow runs full modern and Framework verification against the same package and prepares the candidate before the publication job receives write permission.

The request command validates the repository, main-push event, checkout commit, clean working tree, committed request, package metadata, verification reports, manifest and checksums before creating any tag. It creates the matching tag only if absent and verifies both the local and remote tag commits. An existing tag at another commit is rejected and never moved. It then marks the staged manifest as tag-verified and publishes through the same draft/upload/digest checks as the tag workflow.

The runner creates the tag with its short-lived `GITHUB_TOKEN`. [Token-created push events do not start another workflow run](https://docs.github.com/en/actions/concepts/security/github_token), so this same publication job completes the release. Manual `workflow_dispatch` runs remain dry runs, and pull requests cannot publish.

Leave the request file in place and update its version for the next release request. Ordinary source changes do not trigger this entry point. Reformatting or deleting the file is also a change to its trigger path; an invalid, missing or mismatching request fails without creating a tag.

## Repeat an interrupted publication

Re-running the same tag or main-request workflow is allowed when the existing release and assets match the intended commit and bytes. Assets with different contents are not silently replaced. Investigate the mismatch and release a new version when the package needs to change.

`SHA256SUMS` lets a consumer verify downloaded assets. The release manifest records identity and provenance; checksums are not a separate publisher signature.

For 1.0.0, CI compares the actual candidate package against the checksum-verified published RC.1. Stable preflight also rejects stale benchmark inputs or inconsistent publication evidence.
