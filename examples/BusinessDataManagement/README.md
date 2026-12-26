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
3. Select another saved order or **New order**. An existing reservation counts against other orders. Editing its owner releases the old quantities privately before checking the replacement. Remove a line, save, delete the order and try **Undo save** and **Redo save**. Reset a dirty draft before switching orders.
4. Reload to see persisted orders. If another tab has saved in the meantime, a stale save fails and the draft stays open. Copy any needed edits before reloading.

## What the libraries do

[Model.cs](Model.cs) declares the data first. Immutability warnings fail the build. Invariants generates `Allocation.TryCreate`. The application checks keys, bounds and duplicate lines, then sums quantities by product. ValueCollections gives stored orders ordered value equality. [Workspace.razor](Workspace.razor) uses StructuralView for the generated form, keyed lines, SKU editor, validation, draft history and review. [Ledger.cs](Ledger.cs) validates again before publication. [Store.cs](Store.cs) saves the order and checks the revision in one SQLite transaction.

The [Configuration Editor](../ConfigurationEditor/) deals with hierarchical settings, file migration and selective recalculation. This app exercises cross-order constraints, conflict handling and larger datasets. The host searches the shared, read-only catalogue and sends a 20-row page. Only the selected order, at most 100 lines, needs an edit session. Saved history retains 20 changes per circuit. Reloading clears history. All orders are loaded per circuit, so this design targets bounded local use. It does not handle authentication, catalogue edits, external writes or distributed operations.

## Verify

```sh
dotnet run -c Release -- --check
dotnet run -c Release -- --compare
python3 verify.py
```

The optional Python test uses Playwright and Chromium. It starts the Release build on loopback with a temporary database. The model comparison uses an ordinary immutable C# record as its control. [Results](results.ja.md) distinguish model cost, SQLite transactions and browser response. No new CI or production package is required.
