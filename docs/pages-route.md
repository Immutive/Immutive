# Deploy and recover GitHub Pages

[日本語](pages-route.ja.md) · [Live site](https://immutive.github.io/Immutive/) · [Build and test](../portal/README.md) · [Migration #3](https://github.com/Immutive/Immutive/issues/3) · [Operations #7](https://github.com/Immutive/Immutive/issues/7)

**GitHub Actions deploys one project site at `/Immutive/`.** It includes both languages, search, the shared 404 page and documentation for every product under `products/`. After the live checks pass, `gh-pages` stores the verified site for reuse. Deploying documentation creates no tags or packages.

| Path | Contents |
|---|---|
| `/Immutive/{Product}/`, `/Immutive/{Product}/ja/` | Latest stable release or next if none exists. |
| `/Immutive/{Product}/next/`, `/Immutive/{Product}/v/{version}/` | Development build from main and fixed version from the release tag, respectively. Append `ja/` for Japanese. |
| `/Immutive/{Product}/latest/`, `/Immutive/{Product}/v1/` | Latest stable overall or within 1.x, respectively. |
| `/Immutive/examples/configuration-editor/`, `/Immutive/examples/business-data-management/` | Browser examples built from main for synthetic data only. These stay independent of archived product versions and per-product recovery. |
| `/Immutive/ValueCollections/report/`, `/Immutive/ValueCollections/ja/report/` | Historical report for the deprecated 1.0.2 package. |

Build only the newest stable release of each major (including 0.x) and next. Older stable and minor URLs go to the same major’s newest stable release. Prereleases go to next. Redirects preserve language, query and fragment on supported routes, excluding removed pages and downloads. [Package reports](https://immutive.github.io/Immutive/reports/) link to evidence retained on each GitHub Release. StructuralView shows verified signature availability and only claims a starting version for a confirmed initial major release.

`{Product}` is the directory name under `products/`. StructuralView, Invariants, ValueCollections, Immutability and Purity have versioned sites. In each product’s `versions.json`, `versions[0]` selects the default. The `latest` field is reserved for a stable release and remains `null` until one exists. Candidate quality reports stay in the separate `artifacts/preview` build. For other [libraries in development](https://immutive.github.io/Immutive/#development), Pages builds a `next` guide from the [paired documents](../portal/README.md#add-a-product-guide) on main. Changes to those documents trigger a site build. RollingStatistics also links to the public preview download. Each [release](release-route.md) provides both README files in the package and the quality report as an attachment.

Purity offers a [stable guide](https://immutive.github.io/Immutive/Purity/) and a [development guide](https://immutive.github.io/Immutive/Purity/next/). Append `api/` for attributes and diagnostics or `guide/` for examples and limits after the optional `ja/`. The first release predates the site. Its pages use the README, API and Guide from `purity/v1.0.0`. Changes on main update `next` independently.

For the four StructuralView and five ValueCollections releases that predate the monorepo, use [GitHub Releases](https://github.com/Immutive/Immutive/releases) for the original notes and downloads. [Release discovery](../portal/releases_index.py) checks their tags against the [archive commits](../eng/provenance.json) that omit only the retired workflows and excludes them from the site’s version list and redirects. A moved tag stops the build.

The language link keeps the current URL fragment as soon as the header appears. It also tracks section changes while the search script loads. For older builds, assembly adds the same small script to the shared header of the staged copy. Tagged sources, stored archives, guide text and downloads stay intact.

## Triggers

The [integration workflow](../.github/workflows/integration.yml) builds the site and passes the checked project to the [reusable Pages workflow](../.github/workflows/pages-route.yml). **A manual run on main can deploy to production.** Use a pull request or a local build for review only.

| Event | Effect |
|---|---|
| Pull request | Build and check affected sites without deploying. Skip site work if no site is affected. |
| Push to main | Include changes since the last saved site. Deploy only when a build is needed and checks pass. |
| Weekly, Saturday 19:40 UTC (Sunday 04:40 JST) | Rebuild all product guides and eleven packages. Check mixed versions, candidate reports and isolated recovery, and rehearse release packaging. No deployment or branch update. |
| `workflow_dispatch` on main | Rebuild all product guides from current main and the live release list, then deploy after checks. The weekly package tests run separately. |
| Notification from the [product tag workflow](../.github/workflows/release-route.yml) | After verifying the published assets, the workflow sends the `product-release-verified` type of `repository_dispatch`. The site build reads the public releases and tags again on main and rebuilds all sites. The tag supplies only its own version’s sources. |
| GitHub Release `published` | A successful [notification](../.github/workflows/pages-release.yml) triggers the same full site build on main. |

If the notification fails or the site build does not start, check the published release and its assets, then run the [site workflow](https://github.com/Immutive/Immutive/actions/workflows/integration.yml) manually on main. Leave the published release in place.

## Product reuse

Changes limited to [known experiments](../eng/integration_inputs.py) under `docs/experiments/` keep the product checks and skip the site build. A push to main still picks up pending site changes since the last deployment. New experiment directories and the top-level `examples/` still trigger a full build. When a site starts consuming an experiment, remove it from the exclusions in the same PR.

On a PR or main push, [the planner](../eng/integration_inputs.py) compares changed paths and checks the saved `portal.json` against the live copy. It reuses an unchanged product’s `next/` only after checking the assembly commit, the product’s original commit and the changes since that revision. StructuralView includes the downloadable sources for Invariants, so some changes affect both. A deletion uses the old path. A move uses both paths. A shared generator change, an unknown path or a missing snapshot calls for a full site build.

Each site build checks all input files, regenerates shared navigation and search, and tests the assembled project in Chromium. PRs rebuilding StructuralView and weekly runs also test its full browser suite against the same snapshot.

## Checks

The live inventory check, deployment and hosted tests share one concurrency group. A push and a release notification can target the same main commit with different release lists. Recheck the list inside that group.

1. Require current main, successful peer push checks for the same SHA, matching published inventories and a fresh release lookup. A missing version or changed tag target blocks deployment.
2. Keep the `github-pages` environment restricted to main. The deployment job checks the Actions source, exact project URL, absence of a custom domain and current main. It runs no repository code.
3. Compare the uploaded files with the live site and check bilingual navigation, 404 recovery and Playground calculations. Record the run URL, commit, manifest digest and results.
4. Only after these checks, a separate [storage job](../portal/store.py) verifies the same artifact and replaces `gh-pages` with one parentless commit. It rechecks main and uses `--force-with-lease` against the tip observed before assembly.

## Recovery

- If a live check or storage fails, the site may already be public. There is no automatic rollback. Pause further deployments and compare the deployed artifact (retained for 30 days), live `portal.json` and saved branch. Revert faulty sources through a reviewed PR, then verify the new main.
- If another writer changed the branch, inspect the latest run before retrying. For a missed update or stale snapshot, run the integration workflow manually on current main after resolving the cause. An unexpected branch owner or history stops the run. Do not bypass the lease or restore an older tree over later releases.
- On a full build, [history.py](../portal/history.py) rebuilds any missing release cache entry from its original tag commit. Preserve all tags and original assets. Recovery uses only the monorepo. [Archiving the old repositories](retirement.md) and disabling their Pages sites are separate operations.

## Deployment history

The initial deployment covered eight entry files. The following links preserve earlier checks and revisions.

- [Initial rollout #21](https://github.com/Immutive/Immutive/pull/21) · [Deployment and checks](https://github.com/Immutive/Immutive/actions/runs/51110377457) · [fc9eca2](https://github.com/Immutive/Immutive/commit/fc9eca2c3783f2f96f1f28548cf1bb8387f9ae7385368a4f99ce2157156934ac) · `portal.json` SHA-256 `787b27483d2594381cffef5be1b6e6d818cc746c6ece1e6a67594e30c010751b`
- [Shared design #24](https://github.com/Immutive/Immutive/pull/24) · [Updated eight entry files](https://github.com/Immutive/Immutive/actions/runs/51183819163) · [301b79c](https://github.com/Immutive/Immutive/commit/301b79cbfa06a078f957e6cd006450aa167278279a9e8424f8acae65521ea40d) · `portal.json` SHA-256 `a93f05eb838eaa0a3639c4ce1656b1ec47cfb0c5df0381b79da25d0506da0a01`
- [StructuralView migration #26](https://github.com/Immutive/Immutive/pull/26) · [Checked combined site](https://github.com/Immutive/Immutive/actions/runs/51187767256) · [d7d76dd](https://github.com/Immutive/Immutive/commit/d7d76dd8d0a67b39e4e2e92c67d904621253279c3c276273a5bbc2cac84bce22)
- [Examples and links #28](https://github.com/Immutive/Immutive/pull/28) · [Deployment and checks](https://github.com/Immutive/Immutive/actions/runs/51214097772) · [a7ab7c0](https://github.com/Immutive/Immutive/commit/a7ab7c03883ef8248bb0e5115ad4326c68213bb1a9f3b04fed58103d421fc04a) · `portal.json` SHA-256 `59bd8f64d1b2ab4ee94757f6203b510211f627a730bd35eaa8da37511c7c2001`
