# Build the documentation and Playground

[日本語](README.ja.md) · [Guides](../docs/README.md) · [Open Playground](https://immutive.github.io/StructuralView/playground/)

## Try an order

Use the [OrderReview model](../tests/OrderExample/Order.cs) to compare two immutable orders. The editor replaces the selected snapshot when you leave a number field. All inputs stay in the browser.

1. Start with line 7. Its price falls from 100 to 50 and its quantity doubles. The subtotal stays at 100. Only the price and shipping change in the initial selection.
2. Edit the price to 75 and press Tab. The subtotal becomes 150. Include quantity to see a fourth change.
3. Choose **Save new** for line 7, switch to **All lines** and save again. Restore or delete either preset in the list. Your order edits stay in place.
4. Reset, then add one line under After and one under Before. Both get ID 9. Remove 9 and add another line on one side. Only that side advances to 10.
5. Switch Preview between tree, flat and grouped layouts, then hide shipping. Markdown, HTML, JSON and XML use the displayed fields. The comparison counter stays fixed. The total still includes the hidden change.
6. Try the separate [lazy price example](../examples/ViewComposition/PricedLine.cs). Quantity alone needs no price lookup. Unit price, total and tax share one lookup for the first line.

[Compare the two compiled C# examples](OrderSample/Program.cs) · [Selection code](Playground.Core/Picker.cs) · [Regression tests](Playground.Tests/Program.cs)

[Presets](Playground.Core/Editor.cs) store only the name and selection controls in this tab's `sessionStorage`. They survive reset and reload. When browser storage is unavailable, they last until you leave the page. By key and All lines also demonstrate the library's saved selections. Full order and Price filter are Playground settings. The JSON output tab contains a display report.

## Experiment by use case

Open a number in the [use case table](../docs/use-cases.md) or filter Examples in the Playground by number or API name. Vary the input, inspect the result and find the source and local command on the same screen. [Run a complete workflow](../docs/workflows.md) to combine operations.

## Run locally

From the repository root, use the SDK in [global.json](../global.json), the .NET 10 SDK and Python 3.12 in a virtual environment. The first install and build need network access. Use Chromium with Japanese fonts to record both languages.

```sh
python -m pip install -r site/requirements.txt
python -m pip install -r site/browser-requirements.txt
python -m playwright install --with-deps chromium
python site/build.py
python site/smoke.py
python -m http.server 8000 --bind 127.0.0.1 --directory artifacts/pages
```

Open [the local site](http://127.0.0.1:8000/). The static pages work under a subdirectory too. The browser test starts its own loopback server under `/StructuralView/`. It logs time to the first visible count and encoded framework bytes for this run. Network conditions, caching and hardware affect these numbers. Set `CHROMIUM_PATH` to use an installed Chromium instead of downloading one.

To refresh both README animations after building, install FFmpeg and run the optional recorder. Rebuild to include them in the generated site.

```sh
python site/record.py
```

## Update and publish

- Edit the [English guides](../docs/README.md) and their Japanese counterparts. Add both labels in [navigation.py](navigation.py). The site renders the checked-in Markdown, resolves local links and generates a separate search index per language. Ctrl/Cmd+K opens search. Only the Playground loads WebAssembly. The [public member index](../eng/ApiUsage/README.md) uses static references from the same build. When adding a use case, update both tables, [Samples.cs](Scenarios/Samples.cs) and the corresponding C# file. Include both languages in the first two comment lines.
- [Verify](../.github/workflows/verify.yml) tests the C# examples, builds a trimmed app with the real generator, checks translations and links, then drives Chromium. Pull requests have no deployment step. A push to `main` stores the tested site for 30 days.
- Set **Settings → Pages → Source** to **GitHub Actions**. [Publish Pages](../.github/workflows/pages.yml) deploys the matching artifact after the entire latest `main` push passes. It rechecks the commit and run before deployment. To retry, run Publish Pages on `main` while the artifact is available. After expiry, a new verified push is needed. Running Verify manually does not produce a deployment artifact.
- The site follows the development branch. The release link points to v0.3.0. Building or publishing the site does not publish a NuGet package. [Inter](assets/inter-LICENSE.txt) is served locally under the SIL Open Font License.
