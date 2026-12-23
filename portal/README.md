# Build and test the Immutive site

[日本語](README.ja.md) · [Deployment and recovery](../docs/pages-route.md) · [Design system (Japanese)](../design/README.md) · [Integration CI](../.github/workflows/integration.yml)

Build the bilingual index and four product sites under `/Immutive/`. Keep deployable files separate from candidate reports. These local commands do not publish anything.

| Output | Purpose |
|---|---|
| `artifacts/project` | The Pages build contains development and released versions of each product. |
| `artifacts/preview` | Local review of candidate reports and search. Never deploy this directory. |
| `artifacts/released` | Reusable per-commit cache, kept outside both sites. |
| `artifacts/screens` | Screenshots for visual review. |

## Reproduce the Pages build

Run from a clean checkout at the intended commit with full history and all tags. Use Python 3.12, .NET SDKs 10.0.405 and 11.0.101, Chromium and a Japanese font. Use fresh output paths except for the release cache.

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

[Release discovery](releases_index.py) reads all pages of the GitHub Releases API. An optional read-only `GH_TOKEN` belongs only in the discovery step. Keep it out of historical builds. Use the full main SHA for `--main`. When checking a PR locally, use its main base for this argument and keep the checked-out HEAD for `--commit`.

- Use the [product tag prefixes](../eng/products.json) followed by `x.y.z` or `x.y.z-preview.N` with N ≥ 1. Versions starting with 0 are allowed. Drafts and standalone tags stay out of the index. Invalid versions, private RCs, mismatched channels, missing tags or commits outside main stop the build.
- [history.py](history.py) verifies each cached product, version and commit against `inventory.json`. On a miss, it checks out the tag commit and runs that revision’s generator in a temporary worktree. StructuralView uses [its archive tool](../products/StructuralView/website/releases.py). The other products use `views.render_product`.
- [Assembly](assemble.py) checks the 850 MiB limit, file inventory, sizes, hashes, revisions, local links and anchors. [Deployment checks](production.py) cover approved paths, redirects, canonical URLs and 404 recovery. Use artifacts and caches from a trusted run.

## Candidate preview

Use the verified [quality reports](../assurance/README.md) for all nine packages at the same commit. With an existing verified `artifacts/quality`, start at the site build.

```sh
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

Extract the exact deployed artifact into `artifacts/expected` and set `sha` to the deployed commit. A rebuild may change the WebAssembly bytes. The commands below read the live site.

```sh
python3 -B portal/production.py hosted artifacts/expected --commit "$sha"
python3 -B portal/browser.py artifacts/expected --published
python3 -B portal/hosted_sv.py
```

The hosted check requires a verified Pages build with StructuralView. Verify bilingual redirects, query strings and fragments, navigation, version switching and 404 recovery. The Playground check recalculates non-default inputs in both languages. Run `python3 -B portal/live.py` to check the eight redirects alone.
