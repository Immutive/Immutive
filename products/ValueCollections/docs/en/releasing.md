# Releasing ValueCollections

> **Historical release procedure.** Follow the [monorepo release process](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md) with `valuecollections/vX.Y.Z`. The legacy workflows below are retired.

The [Japanese release procedure](../ja/releasing.md) covers release requests, recovery and public-feed verification.

`Immutive.ValueCollections` ships its analyzer in the same package and has its own version. The product definition in `eng/products.json` lists the package ID and tag prefix. Only `Directory.Build.props` defines the version. Staging and verification reject extra packages, a changed prefix or a second version source.

For trial use, download the CI `release-candidate` artifact, verify the checksums and restore from an isolated local NuGet source. GitHub Packages is optional for sharing release candidates across environments. Check approval, access, available storage and retention before distribution. Ordinary pull requests do not push to this registry. NuGet.org publication requires separate approval.

## Verify an RC using GitHub Packages

Run [GitHub Packages RC](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/.github/workflows/github-packages.yml) manually on main. The default `check` builds `X.Y.Z-rc.N` (positive X and N), exercises consumers and keeps verified nupkg files as Actions artifacts for 14 days. It neither registers nor removes packages. Artifacts in public repositories have different access controls from private packages. Keep confidential data out of them.

Use a candidate newer than published versions. Verify the bundled analyzer with the runtime at the same version. Linux RC checks do not establish Windows support or replace formal quality assessment.

Before registering a private GitHub Packages RC, review the target, dependencies, storage budget, permissions and [ten-generation policy](https://github.com/Immutive/.github/blob/main/docs/releases.md). After approval select `publish` and enter `PRIVATE-RC-10`. The registration job takes the verified originals from the same run. Only after downloading every file and comparing SHA-256 does it retain the ten newest complete generations per group. On failure, wait for indexing and rerun only failed jobs in that run. This workflow creates no tag and never pushes to NuGet.org.
