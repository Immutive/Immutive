# Build the documentation and Playground

[日本語](README.ja.md) · [Guides](../docs/README.md) · [Open Playground](https://immutive.github.io/StructuralView/playground/)

## Try an order

Use the [OrderReview model](../tests/OrderExample/Order.cs) to compare two immutable orders. The editor replaces the selected snapshot when you leave a number field. All inputs stay in the browser.

1. Start with line 7. Its price falls from 100 to 50 and its quantity doubles. The subtotal stays at 100. Only the price and shipping change in the initial selection.
2. Edit the price to 75 and press Tab. The subtotal becomes 150. Include quantity to see a fourth change.
3. Save the selection, reverse the lines and add a line. Full order compares common keys in their relative order and reports the new line separately. Restore the selection to look at line 7 again. Orders retain your edits.
4. Reset, then choose Price filter. The old price of 100 keeps both sides visible. Only By key and All lines support saving in this example. Reset or reload clears the in-memory selection.
5. Switch Preview between tree, flat and grouped layouts. Try Japanese labels with 1.234,56 formatting, then copy Markdown or HTML. The comparison counter stays fixed. Hiding shipping preserves its change in the total.
6. Try the separate [lazy price example](../examples/ViewComposition/PricedLine.cs). Quantity alone needs no price lookup. Unit price, total and tax share one lookup for the first line.

[Compare the two compiled C# examples](OrderSample/Program.cs) · [Selection code](Playground.Core/Picker.cs) · [Regression tests](Playground.Tests/Program.cs)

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

- Edit the [English guides](../docs/README.md) and their Japanese counterparts. Add both labels in [navigation.py](navigation.py). The site renders the checked-in Markdown, resolves local links and generates a separate search index per language. Ctrl/Cmd+K opens search. Only the Playground loads WebAssembly.
- [Verify](../.github/workflows/verify.yml) tests the C# examples, builds a trimmed app with the real generator, checks translations and links, then drives Chromium. Pull requests have no deployment step. A push to `main` stores the tested site for 30 days.
- Set **Settings → Pages → Source** to **GitHub Actions**. [Publish Pages](../.github/workflows/pages.yml) deploys the matching artifact after the entire latest `main` push passes. It rechecks the commit and run before deployment. To retry, run Publish Pages on `main` while the artifact is available. After expiry, a new verified push is needed. Running Verify manually does not produce a deployment artifact.
- The site follows the development branch. The release link points to v0.3.0. Building or publishing the site does not publish a NuGet package. [Inter](assets/inter-LICENSE.txt) is served locally under the SIL Open Font License.
