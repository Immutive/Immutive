# Deploy and recover GitHub Pages

[日本語](pages-route.ja.md) · [Live site](https://immutive.github.io/Immutive/) · [Build and test](../portal/README.md) · [Migration #3](https://github.com/Immutive/Immutive/issues/3) · [Operations #7](https://github.com/Immutive/Immutive/issues/7)

**Immutive/Immutive serves one project site at `/Immutive/`.** It includes both languages, search, the shared 404 page and documentation for all four products. Each product has a development build from main and versioned pages for its published GitHub Releases. Deploying documentation creates no tags or packages.

| Path | Contents |
|---|---|
| `/Immutive/{Product}/`, `/Immutive/{Product}/ja/` | Redirect to the latest stable release, then the latest public preview if needed, then `next`. |
| `/Immutive/{Product}/next/`, `/Immutive/{Product}/v/{version}/` | Append `ja/` to the version path for Japanese. |
| `/Immutive/ValueCollections/report/`, `/Immutive/ValueCollections/ja/report/` | Historical report for the deprecated 1.0.2 package. |

Use `StructuralView`, `Invariants`, `ValueCollections` or `Immutability` for `{Product}`. In each product’s `versions.json`, `versions[0]` selects the default. The `latest` field is reserved for a stable release and remains `null` until one exists. Candidate quality reports stay in the separate `artifacts/preview` build.

## Triggers

The [integration workflow](../.github/workflows/integration.yml) builds the site and passes the checked project to the [reusable Pages workflow](../.github/workflows/pages-route.yml). **A manual run on main can deploy to production.** Use a pull request or a local build for review only.

| Event | Effect |
|---|---|
| Pull request | Validate the change without deploying. |
| Push to main | Verify the current tip and deploy when checks pass. |
| `workflow_dispatch` on main | Rebuild from current main and the live release list after recovery or a missed event. |
| Successful [product tag workflow](../.github/workflows/release-route.yml) | Rebuild from main after publication and asset readback. Releases created with the workflow token do not trigger a separate release event. |
| GitHub Release `published` | After the notification workflow completes, rebuild from main. The release tag supplies only its own version’s sources. |

## Checks

The live inventory check, deployment and hosted tests share one concurrency group. A push and a release notification can target the same main commit with different release lists. Recheck the list inside that group.

Check the Actions source, exact project URL, absence of a custom domain and main-only environment. Require current main, successful peer push checks for the same SHA, matching published inventories and a fresh release lookup. A missing version or changed tag target blocks deployment. The privileged job runs no repository code. Verify the actual uploaded files and browser behavior after deployment, then record the run URL, commit, manifest digest and results.

## Recovery

A failed post-deploy check does not roll back the site. Pause deployments and compare the deployed artifact, hosted inventory and cache. Revert the faulty change through a reviewed PR and verify the new main through the normal pipeline. A GitHub Actions cache miss rebuilds the version from its original commit. Resolve mismatches before retrying. Preserve release tags and original assets. Recovery uses only the monorepo. It requires no redirects from the old URLs. [Archiving the old repositories](retirement.md) and disabling their Pages sites are separate operations.

## Deployment history

The initial deployment covered eight entry files. The following links preserve earlier checks and revisions.

- [Initial rollout #21](https://github.com/Immutive/Immutive/pull/21) · [Deployment and checks](https://github.com/Immutive/Immutive/actions/runs/51110377457) · [fc9eca2](https://github.com/Immutive/Immutive/commit/fc9eca2c3783f2f96f1f28548cf1bb8387f9ae7385368a4f99ce2157156934ac) · `portal.json` SHA-256 `787b27483d2594381cffef5be1b6e6d818cc746c6ece1e6a67594e30c010751b`
- [Shared design #24](https://github.com/Immutive/Immutive/pull/24) · [Updated eight entry files](https://github.com/Immutive/Immutive/actions/runs/51183819163) · [301b79c](https://github.com/Immutive/Immutive/commit/301b79cbfa06a078f957e6cd006450aa167278279a9e8424f8acae65521ea40d) · `portal.json` SHA-256 `a93f05eb838eaa0a3639c4ce1656b1ec47cfb0c5df0381b79da25d0506da0a01`
- [StructuralView migration #26](https://github.com/Immutive/Immutive/pull/26) · [Checked combined site](https://github.com/Immutive/Immutive/actions/runs/51187767256) · [d7d76dd](https://github.com/Immutive/Immutive/commit/d7d76dd8d0a67b39e4e2e92c67d904621253279c3c276273a5bbc2cac84bce22)
- [Examples and links #28](https://github.com/Immutive/Immutive/pull/28) · [Deployment and checks](https://github.com/Immutive/Immutive/actions/runs/51214097772) · [a7ab7c0](https://github.com/Immutive/Immutive/commit/a7ab7c03883ef8248bb0e5115ad4326c68213bb1a9f3b04fed58103d421fc04a) · `portal.json` SHA-256 `59bd8f64d1b2ab4ee94757f6203b510211f627a730bd35eaa8da37511c7c2001`
