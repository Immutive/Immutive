# Orders & inventory

[日本語](README.ja.md) · [Configuration Editor](../ConfigurationEditor/) · [Measurements and trade-offs (Japanese)](results.ja.md)

**Reserve stock for a whole order in one save.** Browse 100,000 synthetic products, add lines, review changes and undo a reservation. This local Blazor Server example uses public APIs from the four products.

## Try it

Use the full repository, SDK 11.0.101 and ASP.NET Core 10. In this folder run the following command.

```sh
dotnet run -c Release --urls http://127.0.0.1:5263
```

Open [the local app](http://127.0.0.1:5263). First launch creates `inventory.db` here. Set `InventoryPath` to a new file in a writable folder for another dataset. Use a dedicated file and trusted local clients. This example has no authentication or user isolation.

1. Search by part of a name or an exact SKU (1 or #1). Filter by category and availability, sort by price, or jump to a page. Expand **Available** for subtotals over all matching products. Values are US dollars, stored in cents.
2. With a fresh database, add SKU 1 twice. Change the quantities to 13 and 28. The two lines need 41 units but only 40 are free. Change 28 to 27 and open **Review**. Return to the editor and **Save**. Free stock becomes zero.
3. Choose a saved order or **New order**. With more than 50 orders, use **Older**, **Newer** or an order page number. The open order stays selected even on another page. An existing reservation counts against other orders. Editing its owner releases the old quantities privately before checking the replacement. Remove a line, save, delete the order and try **Undo save** and **Redo save**. Reset a dirty draft before switching orders.
4. A save from an older revision fails and leaves your edits in place. Choose **Reload stock** to recheck your draft against the latest reservations. This clears saved history but keeps draft undo and redo. If the same order changed or disappeared, the application refuses to apply your draft. Copy your edits before refreshing the browser and review the latest order before entering them again.

## What the libraries do

[Model.cs](Model.cs) declares the data first. Immutability warnings fail the build. Invariants generates `Allocation.TryCreate`. The application checks keys, bounds and duplicate lines, then sums quantities by product. ValueCollections gives stored orders ordered value equality. [Workspace.razor](Workspace.razor) uses StructuralView for the generated form, keyed lines, SKU editor, validation, draft history and review. [Ledger.cs](Ledger.cs) validates again before publication. [Store.cs](Store.cs) saves the order and checks the revision in one SQLite transaction.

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

## Check browser storage locally

[Run the SQLite storage probe](storage.ja.md) to round-trip a synthetic order through a private browser profile and the existing .NET server. The probe requires a local copy of the pinned SQLite archive. It runs independently of the ordering UI. Use the Server app above for stock checks and multi-session editing.

The server now stops writes when the signed 64-bit revision counter is exhausted. Existing orders remain readable. A new save, update, deletion or history write cannot wrap the revision or change the current order.
