# Orders & inventory

[日本語](README.ja.md) · [Configuration Editor](../ConfigurationEditor/) · [Measurements and trade-offs (Japanese)](results.ja.md)

**Reserve stock for a whole order in one save.** Browse 100,000 synthetic products, add lines, review changes and undo a reservation. The Blazor Server and standalone WebAssembly apps share an editor built with public APIs from five Immutive libraries.

## Try it

[Open orders in your browser](https://immutive.github.io/Immutive/examples/business-data-management/?lang=en). On your first visit, add product #1 and set Quantity to 41. Leave the field to check stock. Only 40 are available, so you cannot save. Change the quantity to 1, leave the field and save to see 39 left in stock. Orders stay in this browser. Use sample data only and open one tab at a time.

## Run locally

Use the full repository, SDK 11.0.101 and ASP.NET Core 10. In this folder run the following command.

```sh
dotnet run -c Release --urls http://127.0.0.1:5263
```

Open [the local app](http://127.0.0.1:5263). First launch creates `inventory.db` here. Set `InventoryPath` to a new file in a writable folder for another dataset. Use a dedicated file and trusted local clients. This example has no authentication or user isolation.

Both hosts open in English by default. Append `?lang=ja` for Japanese or `?lang=en` for English. The language button preserves the draft, validation and history. Product and customer names stay as entered.

1. Search by part of a name or an exact SKU (1 or #1). Filter by category and availability, sort by price, or jump to a page. Expand **Available** for subtotals over all matching products. Values are US dollars, stored in cents. The first digit of a SKU remains part of the identifier even if the application customizes number signs.
2. With a fresh database, add SKU 1 twice. Change the quantities to 13 and 28. The two lines need 41 units but only 40 are free. One stock violation marks both quantity fields, even with an unrelated product between them. Enter `oops` instead of 28. Only that input has an error, and saving stays disabled. Correct it to 27 and open **Review**. Return to the editor and **Save**. Free stock becomes zero.
3. Choose a saved order or **New order**. With more than 50 orders, use **Older**, **Newer** or an order page number. The open order stays selected even on another page. An existing reservation counts against other orders. Editing its owner releases the old quantities privately before checking the replacement. Remove a line, save, delete the order and try **Undo save** and **Redo save**. Reset a dirty draft before switching orders.
4. A save from an older revision fails and leaves your edits in place. Choose **Reload stock** to recheck your draft against the latest reservations. This clears saved history but keeps draft undo and redo. If the same order changed or disappeared, the application refuses to apply your draft. Copy your edits before refreshing the browser and review the latest order before entering them again.
5. If a new order's save is unconfirmed, try **Save** again in the same session. The app stops the retry if the revision changed. Copy your edits and refresh the browser. Check saved orders before entering anything again. If the order is there, open it.

Change the customer to “North” on a new order with no lines. The order prompts you to add a product. An invalid customer name has its own field error. If you remove the last line, add a product or undo the removal before saving.

### Edit several lines together

With 40 units of SKU 1 available, add SKU 1 to a new order. Enter 20 for Quantity, leave the field and choose **Duplicate**. The copy appears at the end with a new number. Choose **Move up** or **Move down** to change the order in which lines are saved. Both lines keep their numbers.

Choose **+1 per line** for SKU 1. The two quantities become 21. All lines with the selected SKU count, including those on other pages. The draft shows both stock errors and blocks saving. **Undo edit** restores both quantities to 20 in one step. **Redo edit** reapplies the increase.

[LineActions.cs](LineActions.cs) checks the selected line and current draft before each command. An unreadable SKU or a matching quantity outside 1–99 blocks the whole increase. Duplication requires a known product eligible for addition and a valid quantity of 1–100. An order can have up to 100 lines. Saving and reloading stock temporarily disable line actions.

## What the libraries do

[Model.cs](Model.cs) declares the data first. Immutability warnings fail the build. Invariants generates `Allocation.TryCreate`. The application checks keys, bounds and duplicate lines, then sums quantities by product. ValueCollections gives stored orders ordered value equality. [Workspace.razor](Workspace.razor) uses StructuralView for the generated form, keyed lines, standard SKU input with the current product name, validation, draft history and review. [Ledger.cs](Ledger.cs) rechecks the order and uses `History<T>` from Immutive.StateMachines to prepare a save, undo or redo. [Store.cs](Store.cs) checks the database revision and writes the order in one SQLite transaction. The ledger adopts the new history only after that transaction succeeds.

Order 13 and 28 units of one product with 40 in stock. One `Stock` violation points to both quantity cells. The rule takes the reserved, requested and on-hand quantities. The app keeps the sum and line keys together for each product, and `EditTargets.Rows` maps those keys to the current fields. Replace 28 with `oops` to defer that product’s total while other products are still checked.

The [Configuration Editor](../ConfigurationEditor/) deals with hierarchical settings, file migration and selective recalculation. This app exercises cross-order constraints, conflict handling and larger datasets. The host searches the shared, read-only catalogue and sends a 20-row page. Only the selected order, at most 100 lines, needs an edit session. Saved history retains 20 changes per circuit. Reloading clears history. Each circuit checks the database ID and revision. The first reader loads and validates the entire order book. Readers at the same revision share it. A save publishes the next immutable snapshot only after SQLite commits. The application adds a single-row `database_id` table to existing files when opened. This bounded local example excludes authentication, catalogue edits and direct writes outside the application. Stop all instances before copying or restoring a database. Copies retain the same ID.

## Verify

```sh
dotnet run -c Release -- --check
dotnet run -c Release -- --compare
dotnet run -c Release -- --compare snapshots  # Compare row reconstruction and snapshot conversion
dotnet run -c Release -- --compare collections  # Group saved lines by SKU and count line occurrences
python3 verify.py
python3 sessions.py  # Linux, six browser sessions
```

[Snapshot measurements (Japanese)](../ConfigurationEditor/comparison.ja.md#設定と注文の行の再構築) show conversion costs and how many unchanged rows each approach shares.

The optional Python test uses Playwright and Chromium. It starts the Release build on loopback with a temporary database. The model comparison uses an ordinary immutable C# record as its control. [Results](results.ja.md) distinguish model cost, SQLite transactions and browser response. No new CI or production package is required.

If an order already contains line 2147483647, **Add** and **Duplicate** search from 1 for a free number. Numbers of removed original lines stay reserved until you save the order.

## Run the same editor in a browser

The [standalone host](Browser/) keeps orders in local SQLite storage across restarts. Run these commands in this folder with the SDK and runtime above, Python 3 and curl. The staging script verifies the pinned SQLite archive and builds a new catalogue from synthetic data in a temporary directory.

```sh
dotnet build -c Release
dotnet publish Browser -c Release -o Browser/bin/site
export SQLITE_WASM_TGZ="$(mktemp)"
curl -fsSL https://registry.npmjs.org/@sqlite.org/sqlite-wasm/-/sqlite-wasm-3.55.0-build1.tgz -o "$SQLITE_WASM_TGZ"
python3 publish_storage.py
python3 -m http.server 5264 --bind 127.0.0.1 --directory Browser/bin/site/wwwroot
```

Open [the browser app](http://127.0.0.1:5264/) in Chromium. Use sample data only. Repeat the order above, reload and check that the order and its reservation remain. Undo history and unsaved edits end when the page closes or reloads.

The app requires a secure context (including loopback), OPFS and Web Locks. Use one tab per origin. Close the other tab and reload if the database is busy. Clearing site data or browser eviction can erase orders. There is no synchronization across devices. Use Server to edit in multiple sessions. Both hosts reject writes at the maximum signed 64-bit revision and keep existing orders readable.

With Playwright and Chromium installed, run `python3 verify_browser.py` to check a static subpath, a failed write, an offline retry after startup and a browser restart. [Storage checks and measurements](storage.ja.md) cover the database round trip and the limits of this comparison.

### Loading 100,000 products

The browser worker now returns fixed JSON rows `[id, name, category, cents, stock]`. The 25 batches total 4,278,151 UTF-8 bytes inside the browser, down from 7,978,151 with named fields (`e79ecca`). The SQLite format stays the same. The reader checks row length, types, consecutive IDs and ranges. The browser test swaps price and stock to check that an invalid row blocks startup.

On shared Linux with SDK 10.0.405 and Chromium 156 at 1280×900 over loopback, median time from navigation to 100,000 matches fell from 2.81 to 2.18 seconds on first load and from 2.29 to 1.70 seconds on reload. We used a fresh profile for each variant in three pairs, alternating the order. Production and device timings remain unmeasured.
