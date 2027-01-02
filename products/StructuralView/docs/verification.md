# Verify StructuralView

[日本語](verification.ja.md) · [All guides](README.md)

To try the package in an app, start with the [new app guide](package-usage.md). The steps here cover verification from source. Check out the repository with Git and run [standard verification](#standard-verification).

| Goal | What to run and what to check |
|---|---|
| Try the package | Run the [order example](package-usage.md) from the local feed. Check the price change on line 7. |
| Reproduce a CI result | Use the same commit, OS and runtimes. [Run the repository checks](#standard-verification) on both targets. |
| Evaluate a release candidate | Check the [package contents](distribution.md), [additional evidence](assurance.md) and published app on your own target. |

## Match tests to use cases

For each project and target framework, `python3 eng/verify.py` compares the [use case list](use-cases.md) with the numbers and source files reported by the tests. A gap or duplicate in the list, missing example or skipped use case fails the check. The cross-assembly example runs after packaging.

To add a use case, append the next number. Call `UseCase.Verified(number)` at the point where the test has checked the input, operation and expected result. Link to that file from the list. Raise `MIN_CASES` in [verify_cases.py](../eng/verify_cases.py) to the new count and add the number to [public types and use cases](public-types.md). The checker verifies that every public type from the current package appears exactly once in the mapping and each number has a runnable example. Use the [review checklist](../AGENTS.md) to assess branch coverage, the validity of expectations and any requirements missing from the list.

When changing a public API, update the user code and expected results in the relevant [website guide](../website/README.md) in the same PR. Run `python eng/dev.py check website` for the bilingual reference, downloadable projects and version switching. For [list editing](../website/sample/Lists.cs), the check compares all six lines printed by the extracted project with `--lists`. Exercise each editor using the [environment checks](../eng/README.md).

The legacy Playground serves as a regression suite. CI checks the published C# against the runtime declarations and matches executed source lines to calls. It verifies all 99 inputs against approved results and drives every example at two inputs in both languages. Follow the [update procedure](../site/README.md) to review changes. Keep the [numbered cases](../site/Scenarios/Samples.cs) and [workflows](workflows.md) aligned with the [public API guide](public-types.md). [Compiled references](../eng/ApiUsage/README.md) help investigate indirect use. The review still needs to establish whether the example is representative and easy to follow.

## Environments and test counts

The log reports counts and targets after execution. Standard checks run on Windows and Linux with stable .NET 10 and 11 SDKs. The package targets `net10.0`. The examples use C# 14. Native AOT checks cover generated and handwritten definitions on Linux x64. They do not cover reflection or establish support for other operating systems or architectures.

| Check | .NET 10 | .NET 11 |
|---|---|---|
| Console test projects | 14 | 14 |
| Complete guide programs in separate apps | 18 | 18 |
| Public type inventory from the package | 1 app | 1 app |
| Translations in a separate assembly | 1 app | 1 app |
| Order, tree and composition examples using the package | 3 | 3 |
| First use in an empty directory | 2 procedures with SDK 10 | 2 procedures with SDK 11 |

The standard build uses SDK 11. Both runtimes consume the same `net10.0` library. The [target matrix](../eng/verify_matrix.py) is checked against the test project declarations and the `runtimeconfig.json` for each DLL. Only patch roll-forward is allowed to keep the test on the requested runtime version. A separate package consumer check runs the generator with SDK 10.

English guides use `.md` and Japanese guides use `.ja.md`. Keep each pair side by side and link the two versions at the top. Use relative links within the repository so readers stay on the same branch or tag. Apply the same convention to figures (`.svg` and `.ja.svg`). The [packaged README](distribution.md#follow-links-from-the-package) uses absolute URLs.

The [documentation checks](../eng/verify_docs.py) validate Markdown relative links and heading fragments. Each language's README must lead to every page under `docs` in that language without using a language switch. Link checks skip external URLs and code fences. The checks also verify that translations exist, link to each other, refer to the same guides and samples, and contain matching commands and examples. Reviewers still need to check that both languages convey the same meaning.

The [overview and installation guide](overview.md) supplies the order example for GitHub Pages and offline reading. The checks compare its installation command with the repository README, its code and output with [OrderReview](../examples/OrderReview/Program.cs) and its number formats with [OrderExample](../tests/OrderExample/Program.cs).

The verifier extracts each `Program.cs` from the guides to [type rules and custom states](type-rules.md), [bulk calculations](bulk-pricing.md), [stable IDs](stable-ids.md), [selection components](selection-parts.md), [generated code](generated-shapes.md), [product code filters](filters.md), [display and translation](display-defaults.md), [tables](rendering.md) and [selecting amounts from arrays](sequences.md). It compares the code and expected output in Japanese and English, then runs each shared program once per runtime in its own project referencing only the newly built package. It checks the output against the expected result.
The checks also run the standalone programs for [copying editable inputs](overview.md#take-snapshots-of-editable-data) and [choosing columns at runtime](selection.md#let-users-choose-fields-at-runtime).

The [order client](../eng/package-resources/ResourceClient/Program.cs) references a DLL containing the [shipping model](../eng/package-resources/ShippingModels/Shipping.cs) and translations. Only the model assembly has default translations. The Japanese file supplies the parcel count and standard shipping labels. The check detects missing translations for the shipping method heading and express delivery, then verifies fallback to the default language. Both generated and reflection-based schemas switch from Japanese to English and back.

See [formal analysis, coverage and mutation testing for order and display](quality.md) and [additional quality checks](assurance.md) for their scope and procedures.

## Standard verification

When changing a design decision, follow the examples and tests linked from the [design guide](design.md). Update the design and rationale in the same PR as the implementation and tests. Check that linked examples behave as described.

Use the .NET 11 SDK specified in [global.json](../global.json), a stable .NET 10 SDK and Python 3.9 or later. Run the commands from the repository root. On Windows, substitute `python` for `python3` if that is how you invoke Python.

```sh
python3 eng/verify.py
dotnet run --project benchmarks/StructuralView.Benchmarks -c Release -- --verify
```

The first command builds with warnings as errors and runs the console tests. It checks values, paths, comparisons and formatting across generated, reflection-based and handwritten schemas. It creates a package in a temporary directory, then runs the [order example](../examples/OrderReview/Program.cs) from a consumer with no reference to the source project. It compares the Markdown and HTML output file by file. It also runs the [reflection example](tree.md) from the package and checks the custom tree display against the generated version.

Open the HTML files in `artifacts/guides/` to see each verified program alongside its output. There is one file per runtime. On GitHub Actions, download the `usage` artifact from a successful [Verify run](https://github.com/Immutive/StructuralView/actions/workflows/verify.yml).

[Selection, comparison and display tests](combination-tests.md) enumerate small orders and check results against independently computed expectations.

The [tree reuse tests](../tests/ChangeReuse/ReuseBoundaries.cs) compare one order with two others concurrently. They check that reads and predicate failures are shared and that keys from a finished comparison can be released. The [order example](../examples/OrderReview/Program.cs) checks a price drop from 100 to 50. The [inventory example](../examples/OrderReview/Stock.cs) changes key casing in dictionaries and sets. The examples check lookups and subsequent comparisons.

Checks cover the current [public API and documentation](../website/reference/README.md), [generated code and diagnostics](../tests/StructuralView.GeneratorTests/Program.cs), and [saved selections and matching rules](../tests/SelectionContracts/Program.cs). During v0, CI skips compatibility checks against older packages. See [how to upgrade your application](compatibility.md).

Both [the new app guide](package-usage.md) and [the separate model and app guide](../skills/structuralview/SKILL.md) run with SDKs 10 and 11, each time in a new directory with an empty cache. The [installation checks](../eng/verify_usage.py) inspect restored files, displayed results and the targets of the packaged README links.

A separate check uses the newest installed stable .NET 10 SDK to build the model and client as separate assemblies with the default language version. The client uses `Order.StructureSchema` and `Order.StructureFields` to retrieve the unit price of line 7. The check also verifies that the DLL file version follows the numeric package version and the assembly version follows its major version. The [dynamic fields and attribute-free examples](views.md) run on both .NET 10 and 11.

The second command checks [performance and memory](../benchmarks/README.md). Let concurrent builds finish before running timing measurements.

The [row validation tests](../tests/EditingContracts/DeclaredValidation.cs) run with `dotnet run -c Release -f net10.0 --project tests/EditingContracts`. `UnconstrainedRows` records quantity reads during paste, preview and save. It also checks that instance validation on an untouched row blocks the save, identifies the field and allows a retry. `OriginalRows` checks a factory that replaces row 7, including the diagnostic target and rejection before the save callback. These tests do not set a timing threshold.

Run the [row query measurement](../tests/EditingContracts/RowViewContracts.cs) with `dotnet run -c Release -f net10.0 --project tests/EditingContracts -- --measure-grid`. At 50 and 10,000 rows, filter on price, sort by price and quantity, then group by quantity. The typed query and header operations must produce the same keys, order and headings with counts before comparing time and allocated bytes per query. A separate pass binds and formats price and quantity for each row in the full, already selected list. This excludes rendering and clipboard transfer.

On Windows, run `python eng/verify_desktop.py --measure-grid` from the product root to [measure one cell change](../examples/DesktopPlayground/MeasureGridChange.cs). The regular `--check` verifies selection and diagnostics with 50 rows. The additional measurement starts a separate process on each of .NET 10 and 11, with WinForms and WPF showing the same 10,000 parcels from one draft.

Filter prices above 5000, sort by descending price and select ID 10000. Changing the quantity to 2 keeps the parcel first and updates its total to 20000. Changing the price to 9998.5 gives the first three IDs 9999, 10000, 9998. Both the selection and the quantity diagnostic follow ID 10000. At price 5000, 4999 rows remain. Copying the old selection returns nothing and `TryReveal` cannot redirect the diagnostic to another row. Storage order stays unchanged.

The regular `--check` also changes the quantity of parcel 7. The price of parcel 8 gains a diagnostic and loses edit and copy permissions. WinForms reevaluates the predicate for every row and skips writing the unchanged price of parcel 9. Reverting the change restores permissions and clears the diagnostic on parcel 8. If the host overwrites a cell directly, the next session `Refresh` restores its draft value.

The same check adds parcels 10 and 11, filters their prices and sorts them in descending order. Pasting a higher price moves parcel 10 ahead of 11. Selection must follow parcel 10 through the change and Undo. The grid resolves the source once per refresh and uses the rows from that projection. It still checks permissions and diagnostics across rows. In a nested table, Restore affects the selected field after moving its parent and is denied after access changes.

- During `Set`, `visits` counts calls to each grid's host predicate before header filtering. This predicate accepts every row. Cell reads and painting are outside this count. `Set` measures elapsed time and UI thread allocations in bytes for the full synchronous update. The probe requires exactly one `Changed` event and times the intervals between subscribers surrounding the WinForms and WPF handlers, in that order. The first grid can incur shared validation costs.
- After the update, the probe times WinForms `Refresh` and counts data-cell `CellPainting` events during that call. It then times WPF `UpdateLayout` and the subsequent wait for a dispatcher callback at `ApplicationIdle`. These measurements exclude physical display latency and cannot establish compositor timings.
- After reordering, `Project` runs independently of the controls on the same draft. It warms up once and measures once for each case, with no header operations, sorting alone, filtering alone and both. It checks every key in order. Each time covers a whole query, so these are separate observations from `Set`.

The [shared draft check](../examples/DesktopPlayground/CheckGridSequence.cs) in `--check` shows the same rows in two different orders. Compare each edit with both full results, including a failed batch, an external restriction and a saved row outside the filter. Changes to a single quantity can affect another row's membership, permissions and diagnostic. The grids reevaluate host rules across rows.

The same `--measure-grid` command then writes [repeated samples](../examples/DesktopPlayground/GridTimings.cs) as `GRID_TIMING` JSON for 50 and 10,000 rows. Each operation starts from the same values. The five cases change a quantity, move a row in the sort order, exclude a row, restrict a different row or edit ten quantities together. The subscription and operation orders reverse on alternate rounds. Exclude two warm-ups. With nine rounds the nearest-rank p95 equals the maximum. Report the median and range separately for each runtime, size and operation.

For each `update`, add `syncMs`, `refreshMs`, `layoutMs` and `idleMs` before summarizing time to dispatcher idle. The manual validation callback runs inside notification. The separate `project` replay is independent. Allocations cover the UI thread. The `init` live managed heap delta after forced collections can include framework caches and excludes native memory.

For browser response, run `python site/build.py --components` from the product root, then start the [manual measurement](../site/measure_grid.py) with `python site/measure_grid.py --rounds 9`. Pass `--pages artifacts/pages-before` to test a separately built baseline. Chromium displays 10,000 parcels in pages of 50. The script checks all 50 visible prices, sort direction and page count after navigation, sorting, filtering and reset. After two warm-up rounds, it records milliseconds from the click or change event to the DOM update and to the second animation frame callback. This does not measure physical display or screen reader latency.

[Grid response check](https://github.com/Immutive/Immutive/issues/11) comparing A (`76a8e8d`) with B (value picker and projection changes) in order A, B, B, A. Linux x64, two virtual CPUs on a Xeon Platinum 8573C, SDK 11.0.101, .NET 10 Release WASM, headless Chromium 156.0.8078.79, en-US, 1366 × 900. Each run used a fresh browser for nine measured rounds. Each cell gives the median DOM and frame delays over 18 actions as DOM / frame (frame minimum–maximum).

| Action | Before (ms) | After (ms) |
| --- | ---: | ---: |
| Next page | 42.0 / 55.6 (46.5–91.1) | 23.5 / 37.4 (34.1–58.7) |
| Previous page | 37.0 / 51.1 (47.3–78.1) | 22.7 / 37.6 (32.6–61.4) |
| Price ascending | 105.2 / 110.0 (104.2–137.6) | 100.9 / 106.3 (97.4–127.2) |
| Price descending | 125.8 / 141.6 (131.7–177.0) | 120.6 / 135.9 (125.7–155.4) |
| Next page after sorting | 125.0 / 144.6 (136.2–172.2) | 120.0 / 140.9 (128.5–164.6) |
| Price >=9901 | 78.5 / 87.7 (75.4–97.9) | 78.9 / 86.2 (77.0–98.8) |
| Reset | 41.8 / 58.8 (50.5–79.9) | 26.1 / 41.3 (35.4–61.7) |

In that comparison, only a plain table in storage order avoided rebuilding the complete row order. Every key is still checked. Sorting and filtering still evaluate the full list, and the shared machine introduces variation. These timings do not establish a general speedup for queries. These runs preceded a wording change inside the open picker. They exclude opening the picker and Windows rendering.

**[Paging sorted rows](https://github.com/Immutive/Immutive/issues/80)** took 85.6 ms to the second frame callback, down from 141.2 ms, when only the visible ranks were needed. We repeated the procedure above with a four-CPU quota, comparing A (`e7cc163`) with B (page selection). Each browser ran two warm-ups and nine measured rounds in the A, B, B, A series. We checked all 50 prices after each action. Cells show median DOM / frame delays (frame minimum–maximum) across 18 observations per version.

| Action | Before (ms) | After (ms) |
| --- | ---: | ---: |
| Unsorted next page | 25.8 / 41.5 (35.3–84.4) | 24.9 / 39.2 (34.1–50.5) |
| Price ascending | 102.0 / 108.2 (96.1–132.6) | 68.5 / 72.5 (66.9–117.5) |
| Price descending | 119.7 / 135.2 (127.9–153.4) | 72.4 / 88.1 (81.4–118.6) |
| Next page after sorting | 120.9 / 141.2 (126.8–178.2) | 72.1 / 85.6 (80.2–99.3) |
| Price >=9901 | 71.7 / 78.8 (71.4–123.3) | 75.7 / 84.7 (72.8–128.4) |

In separate builds, we counted key checks in `ViewRows` and reads in `ColumnReader` for nine rounds, using `Stopwatch` and `GC.GetAllocatedBytesForCurrentThread()` around render tree construction. Each action checked every key once and built one tree. Unsorted navigation read no sort values. Sorting and advancing a sorted page each read 10,000 values. For that page change, median row and column acquisition went from 49.5 to 49.9 ms. Including acquisition, `Project()` went from 106.6 to 61.3 ms. Building the tree including projection took 111.0 then 66.7 ms and allocated 7,321,264 then 6,627,368 bytes. This excludes browser allocations and retained memory.

Each render [recomputes the order](../src/StructuralView.Editing/EditRowQuery.cs) to observe edits and permission changes. Only a plain, unedited table sorted by its headers can skip the full rank map. Filters, groups, access rules, change review and revealing an error still use the full query. The filter was slightly slower in this sample. Check other input distributions and devices separately.

On Windows, run `dotnet run --project examples/DesktopPlayground -c Release -- --check` to check [assistive technology access](../examples/DesktopPlayground/AutomationClient.cs), [text scaling and focus](../examples/DesktopPlayground/VisualAccess.cs) and [pasting after moving a column](../examples/DesktopPlayground/OrderTransfer.cs). By default, the two rows are supplied in memory. Add `--clipboard` only on a disposable Windows runner. This option overwrites the system clipboard.

A Windows UI Automation client reads the field name, value and cleared error. On the web, [Chromium's accessibility tree](../site/smoke.py) reveals whether an open menu or unsubmitted filter text becomes part of a column name.

On a disposable GitHub-hosted Windows runner, a [separate check](../eng/WindowsInput/check.ps1) loads the published DLLs from the Windows Playground or the app built from the unpublished packages.

- With 50 of 10,000 rows visible, activate the WinForms Price header and then the WPF header. Run the sequence once with Windows synthetic touch and once with UI Automation `Invoke`. Both grids must show the first ID changing from 10000 to 9951 and back to 10000. Check direction, priority and notification count. The draft must stay unchanged.
- Enable a Windows contrast theme and start a fresh process. Check an invalid price and its correction, colours, diagnostics, focus, layout and taps with text enlarged to 150%. Restore the setting on exit. Running the app with `--check` does not change the Windows theme.

To check 144 DPI on Windows, run the Playground without `--check`. Confirm **144 DPI** and **150%** in the title. Enter `1e-` in Price, then Tab away and Shift+Tab back. Check the label, error, focus and Narrator output. Open **10,000 parcels** on the same monitor, sort Price descending and Shift-click Quantity. In each grid, check that Price is the first key and Quantity the second. Repeat with **Text 150%**, contrast themes and narrow columns. Press Alt+Down on each cell to compare the menu with the heading. Record the display setting and any clipping separately from the spoken text.

The log reports monitor DPI separately from font size. Enlarging text at 96 DPI does not test a 144 DPI display. These checks cannot assess what a person hears, how physical touch feels or how Excel itself behaves.

### Check the three grids with an unpublished candidate

For the [grid acceptance checks](design.md#editing-a-filtered-table), put only the six StructuralView packages and the [minimum Invariants package](../eng/products.json) built from the current commit in `artifacts/grid-v1/feed`. Run these commands from the product root on Windows. The first prepares the example outputs. The [second](../site/check_grid_candidate.py) records the commit, versions and SHA-256 hashes and restores each app into an empty cache. Testing against an already published minimum package is a separate check.

```sh
python site/build.py --components
python site/check_grid_candidate.py artifacts/grid-v1/feed 1.2.0
```

- Before running on .NET 10 and 11, the [Windows check](../eng/verify_desktop.py) compares all six DLLs for WinForms, WPF and their dependencies with the package contents. The separate `invariants_version` argument selects the minimum.
- For Blazor, make test copies of [Playground](../site/Playground/Playground.csproj), Playground.Core, Scenarios and EditingDomain. Replace references to the product projects with references to the candidate packages. The packages include the generators. Verify that all five product entries in `project.assets.json` have type `package`. Check their versions, the SHA-256 of the restored files, CSS and JavaScript. Run the [Chromium checks](../site/smoke.py) for `--components` against that build.

In all three grids, break a quantity tie by city. With cities in ascending order, changing order 8 from Osaka to Zurich changes the display order from 8, 9, 7 to 9, 7, 8. The stored order stays 7, 8, 9. Return candidate results and gaps from [#11](https://github.com/Immutive/Immutive/issues/11) to the [editing acceptance review](https://github.com/Immutive/Immutive/issues/9).

## Measure field extensions and evaluation

Run [measurements by extension scope](../tests/ExtensionScopes/Measurements.cs) separately. Omit `--measure` to run the standard tests for generated types and handwritten definitions.

```sh
dotnet run --project tests/ExtensionScopes -c Release -f net10.0 -- --measure
dotnet run --project tests/ExtensionScopes -c Release -f net11.0 -- --measure
```

The measurements distinguish extending every occurrence of an address, a shared definition and only the shipping address. They also compare reading one or all 256 grandchildren in a parts tree. `extend` measures adding a definition, `cold` includes selection and the first read, `read` reuses a schema with a selection, `changes` counts changes and `delta` sums the amount differences. Each operation checks the result and the number of value and key reads before warm-up, then reports the median of 13 samples. Compare time and allocations in the same environment.

## Compare other libraries

Use the [manual benchmarks](../benchmarks/Competitors/README.md) for matching by line ID and comparing calculated results. They run separately from standard CI. The [measurement records](../benchmarks/README.md#comparisons-with-other-implementations) link to both the measured code and results.

## Native AOT

On Linux x64, install a C/C++ linker and the zlib development package, then run the following command.

```sh
python3 eng/verify.py --aot
```

The [editing and validation example](../tests/StructuralView.AotSmoke/EditLimits.cs) uses project references. It checks duplicate values, a range violation in an untouched row, a warning from a private two-field rule, Undo, Redo and confirmed save. The smoke test also invokes a display provider by name. Standalone `Validate`, arbitrary validation attributes and desktop UI deployment fall outside this Native AOT check.

The checks compile and run native apps for .NET 10 and 11. They include an app with generated and explicitly defined schemas, an order example consuming the local package and a client with translations in a different DLL. The [inventory example](../examples/OrderReview/Stock.cs) saves and restores selections across generated and handwritten definitions and expects just two changes, in the selling price and the shipping code's spelling. Reflection-based paths require dynamic code generation and member metadata. The [OrderTree example](../examples/OrderTree/Program.cs) checks equivalent results under the regular .NET runtime.

### Include translations from another project

With .NET SDK 11.0.101, a Native AOT app fell back to the default language despite `ja/ShippingModels.resources.dll` being present in the published output. The Japanese resources in a `ProjectReference` dependency were missing from the native compiler's inputs.

The [consumer project](../eng/package-resources/ResourceClient/ResourceClient.csproj) uses the `IncludeShippingTranslations` target to set `AssetType` to `resources` for that DLL only when publishing .NET 11 Native AOT. If you encounter this symptom, adapt the target to the referenced assembly's name. The library leaves application build settings unchanged. The [client checks](../eng/package-resources/ResourceClient/Program.cs) cover missing Japanese keys, parent cultures, fallback to the default language and switching to and from English.

## Attach a package to a GitHub release

Follow the [product release procedure](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md). StructuralView ships six packages at the same version. Invariants has its own tag and release. After publication is approved, the Product tag release workflow checks the packages, attaches and verifies them, then downloads them again after publication.

For a downloaded package, [verify the digest or signature for its source](distribution.md#check-a-downloaded-file).
