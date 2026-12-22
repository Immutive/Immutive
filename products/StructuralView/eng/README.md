# Development commands

[日本語](README.ja.md) · [Agent instructions](../AGENTS.md) · [Verification](../docs/verification.md)

Run [dev.py](dev.py) from the repository root with Python 3.12 and Git. Commands return a nonzero status on failure. A failed step stops the sequence. Use `python eng/dev.py check --help` to list checks.

```sh
python eng/dev.py resume
python eng/dev.py trace
python eng/dev.py context --change "HiddenChangeCount"
python eng/dev.py context --path site/Scenarios/Case49.cs
python eng/dev.py check quick
python eng/dev.py check bookmarks --base origin/main
```

| After `python eng/dev.py` | What it does |
|---|---|
| `resume [--github]` | Read design and local Git state. Add GitHub release and open work when starting or resuming. |
| `report progress` | Show [GitHub tracking](github-operations.md), next steps, outstanding decisions, manual checks and revisit triggers. |
| `check github [--release NUMBER]` | Check all records and transfers and optionally a release milestone. Retrieval failures are errors even with `--warn-only`. |
| `check issue NUMBER` / `check roadmap` | Check a single issue and its criteria, or the roadmap, ancestry and classifications. |
| `check handoff` | Run progress and all tracking checks before handing off or reporting completion. |
| `trace [--base REF] [--roslyn] [--proposal FILE]` | Write a trace graph and review findings as HTML and JSON. |
| `context` | Find design decisions and checks by request, path or Git diff. |
| `check quick` | Run the pre-build part of [verify.py](verify.py), including the Python tests, project list, paired guides, examples, required setup links and section order. No .NET build. When changing headings rendered on the legacy site, including benchmarks, follow the [setup instructions](../site/README.md) and run `python -m unittest discover -s site` to check navigation wording. |
| `check contracts` | Run quick checks, build and exercise the contracts, examples and package. Add `--aot` for the Linux x64 Native AOT path. |
| `check bookmarks --base REF` | Check old guide paths, heading IDs and explicit anchors against the working tree. Uses the site packages for Markdown. |
| `check website` | After [v1 website setup](../website/operations.md), check bilingual guides, API, runnable projects, browser interaction and version switching locally. |
| `check blazor` | Publish the [test app](BlazorModes/Host) locally for .NET 10 and 11 and exercise validation, focus, undo, redo and save in Interactive Server, WebAssembly and Auto. Requires [Playwright and Chromium](../site/browser-requirements.txt). Touch is emulated. |
| `check site --base REF` | Check bookmarks, build the site and test it in Chromium. [Setup and expected results](../site/README.md) |
| `check browser` | Repeat the browser checks on the local build. Rebuild with `check site` after changing its inputs. |
| `check invariants-quality` | Check standalone coverage, rebuilds and incremental builds. Generate [quality evidence](quality/README.md). Use `--base SHA` to check append-only history and `--feed DIR` to use the exact release package. |
| `check packages --output artifacts/packages` | Build seven local prerelease packages into a new directory and check installation with each direct reference. |
| `check candidate pack --feed artifacts/candidate` | Build the [unpublished 1.0.0 set](../docs/distribution.md) once. Pass its SHA-256 to the `apps`, `desktop` and `website` checks. |
| `check release PACKAGE --sha256 HASH` | Check a download against the packaging workflow digest, the local release tag and the Release build. [Steps](../docs/distribution.md#check-a-downloaded-file) |
| `check products` | List package IDs, tags and dependency floors. 0.x is for development. |
| `check rehearse --feed DIR --sha256 HASH` | Use the existing candidate to test six packages and their floor without publishing. |
| `check nuget VERSION --sha256 HASH` | Read the public GitHub release, tag and package. Add `--published` to verify the NuGet.org copy and restore with both SDKs. [Steps](#publish-an-existing-release-to-nugetorg) |
| `check published` | Check the [live site](../website/operations.md) over HTTPS. Verify default and package links, compare next with HEAD and test its ZIP, search, tutorial and C# in both languages. No deployment. |
| `check pr NUMBER` | Warn about missing issue and acceptance links. With authenticated GitHub CLI, check a clean checkout, a same-repository PR to main, fast-forward ancestry, merge status and the latest Verify run. Review comments and recheck the head before integrating. |

For `check bookmarks` and `check site`, `REF` defaults to local `origin/main`. No fetch is implicit. Use a known previous commit when both refs point at the same revision. CI uses the PR base or the previous main commit. Keep old anchors with `<a id="old-heading"></a>`. The check applies the current renderer to both sets of sources. If routing or slug generation changes, also compare the generated sites.

Add `--full` to `check site` or `check browser` to exercise every input, search destination and four viewport widths locally. Ordinary CI tests every example at 7 and 33 in Chromium and checks all inputs in .NET. These checks do not measure usability.

## Compare editing behavior across hosts

[`check blazor`](verify_blazor.py) runs the same [generated form](BlazorModes/Client/Editor.razor) in Chromium against local Release builds. The test checks the renderer after activation, including Auto on a cold visit (Server) and after WebAssembly is cached (WebAssembly). Entering zero must disable save. The invalid value and its accessible description survive a language change. The [host](BlazorModes/Host/App.razor) explicitly loads the Japanese satellite assembly even in an English browser. The model's default resources are English. Undo restores the error and redo restores the corrected value. Real touch devices and screen readers still need [separate testing](https://github.com/Immutive/StructuralView/issues/191).

For the keyboard check in #191, start the interactive host from the repository root.

```sh
dotnet run --project eng/BlazorModes/Host -- --urls http://127.0.0.1:5087 --environment Development
```

Open `http://127.0.0.1:5087/server`. Repeat on `/wasm` and `/auto`. Use Tab to reach **Edit scores** and Enter to open the table. Change only the second 5 to 6, then press Tab. In **Scores**, activate **Move second score up** to see `[6, 5]`, then **Undo** to return to `[5, 6]`. **Saved scores** must stay at `[5, 5]` until you activate **Save** in the same section. It then shows `[5, 6]`. The host keeps the accepted value in memory until you reload.

`python eng/verify_editing.py` builds the packages and runs both the [manual bindings](ManualShipment.cs) and the generated bindings against the [same Blazor form](EditingRender.cs). It compares the initial render, invalid input, revert, correction and accepted save. After these checks it counts nonblank physical lines excluding line comments. The manual side includes the adapter and its call. The generated side includes the line with the edit attribute and its call. The model, common schema, UI, storage and tests are outside the comparison. The result measures update bindings for this model only.

`python eng/verify_desktop.py` builds the Windows example. On Windows it also runs both UIs, retries a rejected save and reads the temporary file. Add `--clipboard` only on a disposable Windows runner. It replaces the clipboard contents. For physical Excel, assistive technology, touch and mixed DPI checks, use the [Windows guide](../docs/editing.md#share-the-data-on-windows) and [acceptance checklist](https://github.com/Immutive/StructuralView/issues/191).

## Trace goals and review possible retirements

```sh
python eng/dev.py trace
python eng/dev.py trace --base origin/main
```

To review proposed requirements, save an issue body locally as UTF-8. Include the table below once with a blank line after it. Use なし for no related cases and a repository-relative path or 未登録 for the test. Duplicate IDs and unknown cases fail. Missing or unregistered tests are review items. Proposed relationships do not indicate acceptance or passing tests. The report includes the table contents. Check before sharing.

```sh
python eng/dev.py trace --proposal ../issue.md
```

```text
| 要件 | ゴール | 受入条件 | 関連例 | 検証先 |
|---|---|---|---|---|
| E01 | 同じ対象を編集する | 移動後も元の明細に反映する | 09, 48 | 未登録 |
```

Run on the checkout you want to inspect. The Japanese view uses the [design](../docs/design.md) and [use-case](../docs/use-cases.md) tables, source, tests and recorded outputs from the working tree. This standard-library command neither fetches nor builds or runs tests. It replaces `artifacts/trace/index.html` and `graph.json`. Open the standalone HTML offline. Check for uncommitted content before sharing. External source links point to HEAD. Keep generated files out of Git.

For signature-level impact analysis run `python eng/dev.py trace --roslyn`. Plain `trace` never starts the SDK. The optional mode builds the .NET 10 Release library, Editing, Validation, scenarios, workflows and friend tests using the repository SDK. Tests are not executed. Source, project and SDK version changes invalidate the cache. Remove `artifacts/trace/roslyn.json` after changing external build settings or dependencies.

- Example details separate bindings matching the documented name from other references. XML documentation IDs distinguish public overloads. Consumer model methods are separate. Edges with `evidence=roslyn` include use-site lines and reference kinds. Types and interface implementations are included. EditingDomain, EditingContracts and ValidationContracts also supply method and property references for impact analysis. They do not count towards Playground coverage. A binding does not prove execution.
- Review lists ordinary private/internal methods and properties without detected references from Core, Editing or Validation, separating friend-test uses. Virtual members and debugger display references are among the exclusions. Check implicit calls, dynamic and external uses, and unmerged branches before removal. Verify behavior before and after. `--base` compares documented associations only.

- **Explore.** Start with a goal or search for a symbol or path. Follow example 49 to its expectation, rationale, implementation reference and test file shared with example 48. JSON contains the same nodes and edges. Edge evidence distinguishes written associations (`document`), conventions (`convention`) and possible matches (`name`). IDs containing line numbers are local to a snapshot. Declaration hints scan top-level core C# files. Verify overloads and generated code separately.
- **Review.** Simulate removing a goal or example to see shared links and goals losing their last example. After editing, give `--base REF` a local commit from before the change. It compares associations by example number and goal, design section, example title, API name or test path. Renaming, moving or renumbering can also remove links. Without a base, only the current snapshot is inspected.
- **Decide.** Check nearby design text, workflows, external consumers, persisted settings, compatibility and previous defects. Restore missing links. Before consolidating tests, check that the replacement catches the same failure. Review any retirement with its migration plan. Nothing is deleted.

Review findings do not fail the command. Invalid table formats and missing base revisions can stop generation with a nonzero exit code. Check the exit status and file timestamp before relying on existing output.

## Trace a decision

Start with `context --change`. Words and paths suggest [values and concepts](../docs/design.md#library-value-and-concepts) and [layers L0–L5](../AGENTS.md#要求を受けたときの判断). Check actual examples before editing and use `--base` afterwards. Negation, paraphrases and mixed intent can mislead the heuristic. When revising value, preserve IDs in both concept guides and refer to the adoption goals by name. Use `trace` to navigate these explicit links in either direction.

`context --change` searches Japanese guides, API names, public declarations and Playground descriptions. Results include file names and line numbers. Repeat `--path` for repository-relative paths. Use `--base REF` for tracked changes between a commit and the working tree. Supply untracked paths explicitly. Combine these options as needed. No matches returns exit code 1. Check the source and implementation before drawing conclusions.

The default uses the standard library and returns up to 1,800 characters. For an exact token cap, run `python -m pip install tiktoken` in a virtual environment and use `--budget 1024`. Try 1,536 for compatibility work. The cap covers citations and text in o200k_base tokens. First use needs network access or a cached dictionary.

`--roslyn` also searches signatures and reference locations in `artifacts/playground-api/members.json`. Regenerate it with the [site checks](../site/README.md) for the current checkout. These references cover example consumers only and do not establish execution.

When linking implementation code from the [design guide](../docs/design.md), use a backticked identifier as the link label and link to a test on the same line. `check quick` checks identifier text, bilingual associations and the registered test for any Case linked on the same line. Check symbol resolution and meaning separately.

## Publish an existing release to NuGet.org

For product tags add `--product structuralview` or `--product invariants` to `check nuget` and select the same product in the workflow. Omit the flag and select `legacy` in the workflow for the historical example below.

Start with [GitHub Releases](../docs/distribution.md). Use the original package and the SHA-256 from the successful packaging run. This read-only example checks v0.4.0. Fetch the tag and its history first.

```sh
python eng/dev.py check nuget 0.4.0 --sha256 d6cb7f4b990ee6bccf09df3f6d85e8f336feaba98b1bd2853223fc84dec1a067
```

The [NuGet.org workflow](../.github/workflows/nuget.yml) runs manually on the latest verified `main`. Set `version` without the leading `v` and supply the same digest as `sha256`. Leave `nuget_user` empty for both checks.

For a seven-package release, supply the [checksum list digest](../docs/distribution.md). Uploads follow dependency order, starting with Core, then `Immutive.Invariants`, Validation, Editing, Blazor, WinForms and Wpf. After a partial failure wait for indexing and rerun **publish** with the same version and digest. The workflow queues only missing packages after verifying signatures, owners and payloads of existing packages. Any mismatch or network error stops it before key issuance.

1. **check** is the default. It verifies the public release, tag, asset, digest, package ID and source commit. It cannot obtain an OIDC token.
2. **publish** requires a release decision. Restrict the GitHub environment `nuget` to the `main` branch. On NuGet.org choose `Immutive` as package owner. Use a [Trusted Publishing policy](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing) for repository owner `Immutive`, repository `StructuralView`, workflow file `nuget.yml` and environment `nuget`. Limit the policy to the package IDs in this release. Only the first upload needs permission to create a package. Use the policy creator’s NuGet.org profile name for `nuget_user`. Workflow inputs are visible. Never supply a key or an email address. Only the publish job requests a temporary key. It rechecks the file and sends it without rebuilding.
3. **verify-published** checks the NuGet.org signature, the owner `Immutive` recorded at signing and every other ZIP entry. It runs the quick start with both SDKs using only NuGet.org and empty caches. For older versions it reads the quick start from the verified tag. Tags without this guide receive package and signature checks only. When the source and release versions match, it also runs the order tutorial and the two-project example. Local builds test the same commands against a local package. Run the online check after indexing by adding `--published` to the command above. If the upload outcome is uncertain, check the status before retrying verification. A published ID and version cannot be replaced.

## Commit under an agreed identity

Run `git config --local structuralview.agentIdentity "Name <email>"` once, substituting the agreed name and email. Keep this value outside version control. It does not change Git's author or committer. Review and stage only the intended files first.

```sh
python eng/dev.py check identity
python eng/dev.py commit -m "Check old guide links"
```

The commit command checks whitespace and both identities, runs Git with hooks enabled, then checks both identities again and compares the committed tree with the reviewed index. A failure after creation leaves the commit in place. Inspect HEAD before any push. No command pushes or merges.

## Add a check

Reuse an existing verb and target when possible. Give new behavior a reproducible input, a clear failure and a test that distinguishes it from nearby valid behavior. For example, [the bookmark tests](../site/test_bookmarks.py) remove a heading and then retain its ID. Keep decisions about compatibility, expected results and publication with the reviewer.

## Verify an RC using GitHub Packages

Run [GitHub Packages RC](../.github/workflows/github-packages.yml) manually on main. The default `check` builds `X.Y.Z-rc.N` (positive X and N), exercises consumers and keeps verified nupkg files as Actions artifacts for 14 days. It neither registers nor removes packages. Artifacts in public repositories have different access controls from private packages. Keep confidential data out of them.

Check `invariants` first, then the six `structuralview` packages together. Before a stable floor exists, specify a registered `invariants_rc` and its independently verified `invariants_sha256`. Cleanup stops if a retained Validation RC needs that version.

Before registering a private GitHub Packages RC, review the target, dependencies, storage budget, permissions and [ten-generation policy](https://github.com/Immutive/.github/blob/main/docs/releases.md). After approval select `publish` and enter `PRIVATE-RC-10`. The registration job takes the verified originals from the same run. Only after downloading every file and comparing SHA-256 does it retain the ten newest complete generations per group. On failure, wait for indexing and rerun only failed jobs in that run. This workflow creates no tag and never pushes to NuGet.org.
