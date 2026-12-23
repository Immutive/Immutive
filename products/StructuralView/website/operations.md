# Check and operate versioned documentation

[日本語](operations.ja.md) · [Assembly and recovery](releases.py) · [Package checks](publish.py) · [Versioned Pages](../.github/workflows/website.yml)

## Immutive project Pages

Run from the root of `Immutive/Immutive` with Python 3.12 and the .NET 10 and 11 SDKs. The product CI runs the full browser and multi-version suite with `python3 -B eng/website_ci.py`. To stage the product under `/Immutive/StructuralView/` for the [project workflow](https://github.com/Immutive/Immutive/blob/main/docs/pages-route.md), use a new output directory.

```sh
python3 -m pip install -r products/StructuralView/website/requirements.txt
python3 -B eng/website_ci.py --project --output artifacts/structuralview
```

This builds and checks `next` for the checkout, including downloads, source links and the WebAssembly runtime. It leaves publication to the project workflow. To preserve stable releases, pass `--archive PATH` pointing at a trusted snapshot containing `catalog.json` and the corresponding version directories. Each version is verified and copied into temporary storage before replacing `next`. Omitting this input produces only `next`. The input snapshot is never changed.

The version assembler accepts `--url https://immutive.github.io/Immutive/StructuralView/` for canonical links and product 404 navigation. GitHub Pages serves the project’s root 404 for missing paths. Only the latest stable version is included in `sitemap.xml`, so a development-only build has no sitemap. Preserve the tested output for deployment and comparison because independent WebAssembly builds can have different fingerprints.

## Check the standalone site

Run these commands from the repository root with Python 3.12, the SDK in `global.json` and the .NET 10 SDK. Use an empty output directory.

```sh
python -m pip install -r website/requirements.txt
python -m playwright install --with-deps chromium
python eng/dev.py check website
python website/releases.py put --archive artifacts/archive --site artifacts/website --version next --sha "$(git rev-parse HEAD)"
python website/releases.py assemble --archive artifacts/archive --output artifacts/public/StructuralView
python -m http.server --bind 127.0.0.1 --directory artifacts/public 3000
```

Visit `http://127.0.0.1:3000/StructuralView/ja/`. With no stable versions this opens `next/ja/`. To use system Chromium for the version tests, set `CHROMIUM_EXECUTABLE_PATH` to its path.

[Verify](../.github/workflows/verify.yml) runs the bilingual build and multi-version tests on PRs and main. Synthetic releases live only in temporary directories. A second test mounts one development build under three paths, runs C# and checks WebAssembly requests and selection across language and version changes. The browser test starts at the English guide, switches to an older version, Japanese, latest stable and development, then checks the notice for an unavailable editing page. Separate assertions cover version ordering, correction, recovery, newer releases, corruption, storage and missing packages. `--verify-core` exercises the published 0.4.0 comparison code. Legacy `?case=` and `?workflow=` queries display a notice about the new scenario. A bilingual Pages 404 links to both entry points and the archive record for retired paths. Historical v0 material remains under [archive records](https://github.com/Immutive/Immutive/blob/main/docs/retirement.md).

## URLs and storage

| URL suffix | Contents |
|---|---|
| `/`, `/ja/` | Latest stable in English or Japanese. Development until the first release. Short page URLs follow the same rule. |
| `/v/1.2.3/guide/`, `/v/1.2.3/ja/guide/` | Guide tested against a specific product release. The number illustrates the URL format. |
| `/next/`, `/next/ja/` | Tested development build from main. |

Share the address after redirection. Switching languages keeps the version. Switching versions keeps the language and page, including its query and fragment when available. Missing destinations open that version’s localized home page with an explanation. Every stable patch appears in numeric order so readers can distinguish fixes and dependencies. More than five releases are grouped by minor version.

The independent `sv-pages-archive` branch holds static outputs. Each directory contains bilingual guides, migration notes, API, Examples, Playground, search, runtime assets, samples, product SHA and package list. The generated `catalog.json` stores product and documentation SHAs separately alongside packages, size and content digest. Assembly verifies each digest and generates per-version route maps and a shared `versions.json`. Existing releases can discover new ones without source duplication or rebuilding.

## Legacy repository deployment and rollback

1. Use GitHub Actions as the Pages source and restrict the `github-pages` environment to main. Let Actions append to `sv-pages-archive` and protect this branch against deletion and force pushes with GitHub rules.
2. Versioned Pages publishes when the repository variable `SV_VERSIONED_PAGES` is unset or `true`. Only `false` enables the legacy [Publish Pages](../.github/workflows/pages.yml) workflow. Other values disable both. Wait for all runs and pending approvals to finish before switching. For rollback, check that the latest successful main Verify still has its site artifact, set the variable to `false` and run Publish Pages on main.
3. To redeploy after Verify succeeds on main, run Versioned Pages from main with `refresh`. For first use only, provision an independent archive branch with an empty `catalog.json` (`{}`) or dispatch with `initialize=true`. If the archive has ever existed, restore backups instead of reinitializing it.
4. Record the archive SHA from the summary. At the deployed main commit, run `python eng/dev.py check published` to check default and legacy package URLs, the development revision, search, download, tutorial and C# in both languages. When available, check the link from an older release to latest. Product publication and feature approval remain separate decisions.

Successful main Verify or NuGet.org workflows subsequently trigger synchronization. Only missing public stable releases from v1 onward are added. The workflow verifies the tag’s ancestry on main, Verify result, release digest, product SHA, known dependencies, NuGet.org signature and owner, and matching package contents apart from the signature. It builds the tagged site with the explicit set of published packages and tests it in Chromium. Features under development require their own release before inclusion. If indexing is pending, rerun `verify-published` or `refresh` once NuGet.org serves every package.

For independently versioned releases, the selector follows `structuralview/vX.Y.Z`. The tagged `eng/products.json` specifies the minimum Invariants version. The build verifies the corresponding `invariants/vA.B.C` release and records its version and SHA alongside the StructuralView revision. Installation commands, the sample ZIP, API and quality report use that dependency. Publishing Invariants alone does not replace an archived site. Existing `vX.Y.Z` releases retain their original verification procedure.

## Corrections and recovery

- **Correct wording.** In a checkout of the release tag, edit both languages under `website/content/` or correct API text in `website/reference/translations.tsv`, `website/reference/supplement.tsv` or `website/reference/guidance.tsv`. Keep the signature fingerprint in `website/reference/surface.json` fixed to the tag. Save the output of `git diff -- website/content website/reference` as a cumulative patch in `website/errata/<version>.patch` on main. Include common corrections in the main sources. After review and merge, run Versioned Pages with `correct` and the product `version` without the leading v. Only that tag is patched and retested. The product SHA and packages stay fixed. The documentation revision becomes the main SHA. Changes to executable code are rejected.
- **Retry a deployment.** Check whether the archive commit exists. Use `refresh` to redeploy a stored build or retry after a concurrent update on main or the archive. Serialized workflows recheck main and the archive parent before a fast-forward push. A subsequent run reconciles releases missed when GitHub replaces a queued run. Repeat canceled manual corrections or recoveries explicitly.
- **Recover one version.** Choose `recover`. Set `version` to the affected release or `next` and `snapshot` to a known good full archive commit SHA. The workflow verifies the old build and appends a new commit while keeping other versions. Fix main as well because the next sync refreshes development.
- **Monitor storage and caching.** Actions artifacts only transfer files between jobs. Back up the archive branch and its history regularly. Assembly stops above 850 MiB unpacked, allowing headroom under the [Pages 1 GB limit](https://docs.github.com/pages/getting-started-with-github-pages/github-pages-limits). Use measured sizes including runtime assets to forecast capacity. Plan content-addressed sharing or a hosting change before reaching the limit. No release is automatically removed. Each version uses a hashed runtime path. The selector requests fresh version and route lists. Redirects, development and older builds use `noindex`.
