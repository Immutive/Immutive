# Check and operate versioned documentation

[日本語](operations.ja.md) · [Assembly and recovery](releases.py) · [Project verification](https://github.com/Immutive/Immutive/blob/main/portal/README.md) · [Deployment and recovery](https://github.com/Immutive/Immutive/blob/main/docs/pages-route.md)

## Check the current build

Run from the root of `Immutive/Immutive` with Python 3.12 and the .NET 10 and 11 SDKs. Start with an empty output directory. The [StructuralView website workflow](https://github.com/Immutive/Immutive/blob/main/.github/workflows/structuralview-website.yml) runs the full check for relevant changes.

```sh
python3 -m pip install -r products/StructuralView/website/requirements.txt
python3 -m playwright install --with-deps chromium
python3 -B eng/website_ci.py
```

The CI workflow uses `python3 -B eng/website_ci.py --install-browser` to prepare Chromium during site generation. While the API reference builds, one worker checks the full sample ZIP and then the isolated Core example. The browser tests use the checked site and a separate copy for temporary versions. CI uses separate Chromium processes for English and Japanese. All checks must pass before assembly. Project Pages staging uses its own build.

To check just the Core example, run the following command from the same directory. It builds the Quickstart and comparison console apps from a temporary copy of the downloadable `next` ZIP. Both use Core and its generator from this checkout. The test checks both changed coordinates, six combinations of inputs and scope, and the console results. Release downloads still pin their package versions.

```sh
python3 -B products/StructuralView/website/sample_build.py --verify-core
```

The full check also exercises bilingual guides, search, API references, downloads and the WebAssembly runtime. Temporary releases test version ordering, corrections, recovery, missing pages, storage limits and corrupted inputs. Chromium checks that switching languages and versions loads the right runtime and retains the selection. Set `CHROMIUM_EXECUTABLE_PATH` to use a local Chromium executable for the version tests.

## Preview the product by itself

From the monorepo root, stage the product at the same path as the public site. This command checks the generated files and leaves deployment to the project workflow.

```sh
python3 -B eng/website_ci.py --project --output artifacts/public/Immutive/StructuralView
python3 -m http.server --bind 127.0.0.1 --directory artifacts/public 3000
```

Open [the local guide](http://127.0.0.1:3000/Immutive/StructuralView/). The default destination is currently `next/`. For navigation between products, project-wide 404 handling and both languages, use the [combined preview](https://github.com/Immutive/Immutive/blob/main/portal/README.md).

The standalone assembler uses `https://preview.invalid/StructuralView/` as a placeholder. The `--project` command passes `--url https://immutive.github.io/Immutive/StructuralView/` to set canonical links and the product 404 return path.

## Versions and storage

| URL suffix | Contents |
|---|---|
| `/`, `/ja/` | English and Japanese. Short URLs use the latest stable release when available, then fall back to development. |
| `/next/`, `/next/ja/` | Development build from the current checkout. |
| `/v/1.2.3/guide/`, `/v/1.2.3/ja/guide/` | Example of a guide tied to a stable product version. |

Share the address after redirection. Switching languages keeps the version. Switching versions keeps the language, page, query and fragment when available. A missing destination opens the localized home page with an explanation. Patches are sorted numerically. More than five releases are grouped by minor version. Only the latest stable release enters the sitemap.

For a local archive rehearsal, add `--archive PATH` to the product staging command. Use a trusted snapshot containing `catalog.json` and the version directories. Each entry records product and documentation revisions, package IDs, size and a content digest. Assembly verifies each version and copies it to temporary storage before replacing `next`. It rejects an output larger than 850 MiB and never updates the input snapshot.

## Publication, corrections and recovery

- The [Immutive project workflow](https://github.com/Immutive/Immutive/blob/main/.github/workflows/pages-route.yml) publishes the bilingual portal and StructuralView together after approval of a specific main commit. The current production check accepts only `next`. Adding stable versions requires a reviewed archive source and a corresponding change to that check. Exclude integration previews and candidate quality reports from Pages.
- For a future stable site, use the verified `structuralview/vX.Y.Z` tag and the declared minimum `invariants/vA.B.C`. Record each package version and commit. Use that dependency in installation commands, sample, API and quality report. A separate Invariants release leaves existing archives intact.
- For a wording correction, review both languages in `website/content/` and the affected translation, supplement or guidance tables in `website/reference/`. Keep the published source, package identities and `surface.json` fixed. Record the documentation revision separately. Check the corrected version and confirm newer versions are preserved. Use `releases.py recover` on a disposable archive to rehearse restoring one version from a verified snapshot.
- After deployment, compare the hosted site to the exact `verified-project` artifact. WebAssembly fingerprints can change between builds. If verification fails, pause further deployments and follow the [project recovery procedure](https://github.com/Immutive/Immutive/blob/main/docs/pages-route.md). Restore the last known good content through a reviewed PR and a newly approved main commit. Keep [historical records](https://github.com/Immutive/Immutive/blob/main/docs/retirement.md) separate from deployment inputs.
