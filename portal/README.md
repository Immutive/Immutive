# Build and test the Immutive site

[日本語](README.ja.md) · [Deployment and recovery](../docs/pages-route.md) · [Design system (Japanese)](../design/README.md) · [Integration CI](../.github/workflows/integration.yml)

Build the bilingual index and guides for every directory in `products/` under `/Immutive/`. Keep deployable files separate from candidate reports. These local commands do not publish anything.

| Output | Purpose |
|---|---|
| `artifacts/project` | Latest stable release of each major and next. |
| `artifacts/preview` | Local review of candidate reports and search. Never deploy this directory. |
| `artifacts/released` | Reusable per-commit cache, kept outside both sites. |
| `artifacts/screens` | Screenshots for visual review. |

## Add a product guide

1. Add `products/{Product}/README.md` and `README.ja.md` together. Use the product name as the directory name and start with a short description of what the library does. The build discovers the folder and adds it to the product menu, [development list](https://immutive.github.io/Immutive/#development) and search. No separate site registration is needed.
2. For products without a dedicated generator, the two guides appear at `/{Product}/next/` and `/{Product}/next/ja/` under the project root. The product roots redirect there. Optional pairs named `API`, `Guide`, `PERFORMANCE` and `samples/Workflows/README` with the same two extensions add `api/`, `guide/`, `performance/` and `workflows/` respectively. Other files stay in the repository.
3. Use paragraphs, links, lists, tables and fenced code examples. Match the order and levels of `##` and `###` headings across languages so readers can switch languages within a section. A missing translation or incompatible heading structure fails the build.
4. Review the PR build. On main, even a documentation-only change updates Pages after checks pass. Versioned releases and package distribution have separate workflows.

## Try the browser examples

Each product name opens the default version. The adjacent version label expands that product’s version list. Both `#versions` and `#libraries` lead to this list. App links and search results carry the selected language in `?lang=ja` or `?lang=en`. The examples share [language switching](../examples/app.js) and [styles for guides and comparisons](../examples/app.css).

The Pages build publishes six examples from four projects in its own checkout. Configuration Editor, Business Data Management and Factory Simulator each have one entry. Workflow Lab has three. Switching or restoring a product version leaves these apps alone. Saved sites containing the original two or three examples remain valid for reuse and recovery. Every fresh build requires all four projects. To preview them without the product archives, install the SDKs and Playwright described below and run these commands from the repository root.

```sh
python3 -B portal/site.py build --examples --output artifacts/apps
python3 -B portal/browser.py artifacts/apps --screens artifacts/app-screens
```

The pinned [SQLite archive](../examples/BusinessDataManagement/storage.ja.md) is downloaded from npm and checked against its SHA-512 before extraction. Set `SQLITE_WASM_TGZ` to use the same local archive. Only a freshly generated synthetic catalogue, runtime assets and notices are staged. Database export and failure injection stay in the local probe. Browser checks use a disposable profile to change the editor language and save and reload a synthetic order.

[Factory Simulator](../examples/FactorySimulator/README.md) runs entirely in WebAssembly without a database. Its educational sample starts at 48,000 bottles/day. The browser check raises filling speed from 100 to 120 through the tree, checks 52,800 in the table, then enters 0 after sorting and checks that the last valid result is held. It checks correction, language switching with invalid input, direct subpath loading and reloads in both languages at all four widths. Screenshots distinguish initial, preview and held states. The printed input-to-frame time includes automation and is not a hardware-input latency measurement.

[Workflow Lab](../examples/WorkflowLab/README.md) shares one WebAssembly runtime across Device Control, Data Processing and Reporting. Open `examples/workflow-lab/?lang=en&sample=device` or change `sample` to `data` or `report`. Each example has its own card and search result. These simulations use no external service. Reloading clears the in-memory state. The build runs each project's `Checks` for Factory Simulator and Workflow Lab before publishing it. All four projects’ assets and SDK payloads are checked against the file list and hashes within the existing 850 MiB site limit.

## Reproduce the Pages build

After a normal product tag workflow publishes and checks its downloads, or when you run integration manually on main, CI rebuilds all product guides and deploys through GitHub Actions after verification. PRs never deploy. A main push builds and deploys only when a site is affected, including changes since the last saved site.

Run from a clean checkout at the intended commit with full history and all tags. Use GitHub CLI, Python 3.12, .NET SDKs 10.0.405 and 11.0.101, Chromium and a Japanese font. Use fresh output paths except for the release cache.

```sh
set -eu
sha=$(git rev-parse HEAD)
mkdir -p artifacts
python3 -m pip install -r products/StructuralView/website/requirements.txt
python3 -m playwright install --with-deps chromium
python3 -B -m unittest discover -s portal -v
python3 -B portal/releases_index.py --main "$sha" > artifacts/releases.json
python3 -B eng/website_ci.py --preview-archive --output artifacts/snapshot
env -u GH_TOKEN -u GITHUB_TOKEN python3 -B portal/site.py build --sv-archive artifacts/snapshot \
  --cache artifacts/released --releases artifacts/releases.json --output artifacts/project
python3 -B portal/production.py verify artifacts/project --commit "$sha"
python3 -B portal/browser.py artifacts/project --screens artifacts/screens
```

[Release discovery](releases_index.py) reads all pages of the monorepo’s Releases API with `gh api`. Use an authenticated GitHub CLI or a read-only `GH_TOKEN` for this step. Keep credentials out of historical builds. Use the full main SHA for `--main`. When checking a PR locally, use its main base for this argument and keep the checked-out HEAD for `--commit`.

For the nine releases from before the monorepo, find the product tag (for example `structuralview/v0.1.0` or `valuecollections/v1.0.0`) in [GitHub Releases](https://github.com/Immutive/Immutive/releases) to read the original notes and download assets. These versions predate the site generator. Discovery checks each tag’s commit against the [import record](../eng/provenance.json) and excludes matching releases from the site and its stable redirects. A mismatch stops the build.

- For [products with versioned sites](../eng/integration_inputs.py), discovery reads [product tag prefixes](../eng/products.json) followed by `x.y.z` (including 0.x) and an optional suffix of `-alpha.N`, `-beta.N`, `-rc.N` or legacy `-preview.N` with N ≥ 1. Drafts and standalone tags stay out of the index. Invalid versions, mismatched channels, missing tags or commits outside main stop the build. The StateMachines and RollingStatistics guides stay under `next/` whether or not a GitHub Release exists.
- [history.py](history.py) verifies each cached product, version and commit against `inventory.json`. On a miss, it checks out the tag commit and runs that revision’s generator in a temporary worktree. StructuralView uses [its archive tool](../products/StructuralView/website/releases.py). The other products use `views.render_product`.
- [Assembly](assemble.py) checks the 850 MiB limit, file inventory, sizes, hashes, revisions, local links and anchors. [Deployment checks](production.py) cover approved paths, redirects, canonical URLs and 404 recovery. Use artifacts and caches from a trusted run.

## Reuse an unchanged product

After the live checks pass, [store.py](store.py) saves the complete site on `gh-pages` as a single parentless commit. It checks the current main SHA and uses a lease on the previous branch tip to avoid overwriting concurrent updates. In `portal.json`, `commit` identifies the assembly, `nextCommits` records the source commit for each product’s `next/` tree and `releases` maps exact versions to tag commits. Keep all release tags and source history.

For example, to rebuild Immutability alone, first obtain a fresh `artifacts/releases.json` as above. The [CI planner](../eng/integration_inputs.py) checks that the saved and live manifests match, the recorded commits are ancestors of HEAD and no inputs to the other four sites have changed. Fetch the latest `origin/gh-pages` and check these conditions before running the example locally. A first build or a shared change calls for the full build above.

```sh
set -eu
lease=$(git rev-parse --verify refs/remotes/origin/gh-pages)
LEASE="$lease" python3 -B eng/integration_inputs.py --extract
env -u GH_TOKEN -u GITHUB_TOKEN python3 -B portal/site.py build \
  --reuse-site artifacts/reused --reuse-product StructuralView \
  --reuse-product Invariants --reuse-product ValueCollections --reuse-product Purity \
  --cache artifacts/released --releases artifacts/releases.json --output artifacts/partial
python3 -B portal/production.py verify artifacts/partial --commit "$(git rev-parse HEAD)"
```

The builder checks the complete input, rejects a missing or moved release, and rebuilds the shared index, search and redirects in a fresh directory. For a StructuralView change or a new StructuralView release, replace `--reuse-product StructuralView` with `--sv-archive artifacts/snapshot` from the full build. Use `--previous` only for local previews and recovery exercises.

Build only the newest stable release of each major (including 0.x) and next. Older stable and minor URLs go to the same major’s newest stable release. Prereleases go to next. Redirects preserve language, query and fragment on supported routes, excluding removed pages and downloads. [Package reports](https://immutive.github.io/Immutive/reports/) link to evidence retained on each GitHub Release. StructuralView shows verified signature availability and only claims a starting version for a confirmed initial major release.

## Candidate preview

CI checks candidate reports and rehearses recovery during weekly integration on Saturday at 19:40 UTC (Sunday 04:40 JST). That run skips deployment and leaves `gh-pages` unchanged.

Use the verified [quality reports](../assurance/README.md) for the entire integration feed at the same commit. With an existing verified `artifacts/quality`, start at the site build.

```sh
export CI=true ContinuousIntegrationBuild=true
python3 -B eng/integrate.py --feed artifacts/feed
python3 -B assurance/report.py build --feed artifacts/feed --out artifacts/quality --commit "$sha"
python3 -B assurance/report.py verify --feed artifacts/feed --out artifacts/quality --commit "$sha"
python3 -B portal/site.py build --previous artifacts/project --quality artifacts/quality --output artifacts/preview
python3 -B portal/site.py verify artifacts/preview
python3 -B portal/browser.py artifacts/preview --candidates
python3 -B portal/rollback.py artifacts/preview
```

The candidate check exercises both languages at 1280 px, including the WPF report’s identity and digest. The rollback rehearsal restores one development tree while preserving a later change to another product. Production recovery goes through a [reviewed PR](../docs/pages-route.md).

## Browser review

The [browser checks](browser.py) use a local server at `/Immutive/`. Review the before and after PNGs side by side at 390, 768, 1280 and 1920 px. Check Japanese wrapping, code and tables, keyboard focus, and the product and version identity. For a quick local check without a StructuralView build or release lookup, use the following commands.

```sh
python3 -B portal/site.py build --output artifacts/local
python3 -B portal/browser.py artifacts/local --screens artifacts/local-screens
```

- Open search with `/` and try `TryCreate` or `ＩＭＭ００２`. Check the product, version and language. The 1.0.2 report belongs to the deprecated channel. Search stays in the browser.
- The [portal](landing.py) and [product examples](views.py) use the same C# in both languages. Define each type before use and keep top-level statements in a separate file. Expect `True` then `False` for Order and `False` then `True` for Window. Check that the Immutability example triggers IMM001 and IMM002 once each and that the fix clears both.

## Verify a deployment

Extract the deployed run’s `verified-project-*` artifact (retained for 30 days) into `artifacts/expected` and set `sha` to the source commit on main. If live checks or storage failed, `gh-pages` may still hold the previous site. A rebuild may change the WebAssembly bytes. The commands below read the live site.

```sh
python3 -B portal/production.py hosted artifacts/expected --commit "$sha"
python3 -B portal/browser.py artifacts/expected --published
python3 -B portal/hosted_sv.py
```

The hosted check requires a verified Pages build with StructuralView. Verify bilingual redirects, query strings and fragments, navigation, version switching and 404 recovery. The Playground check recalculates non-default inputs in both languages. Run `python3 -B portal/live.py` to check the eight redirects alone.
