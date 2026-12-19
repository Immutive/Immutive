# Edit an immutable value and validate it before saving

[日本語](editing.ja.md) · [All guides](README.md)

**Development preview**　[Comparing two values](quick-start.md) assumes you have both versions. What if someone is still typing? A blank input or a number outside the permitted range should leave your saved object valid.

## Check the first change

[Open the draft in the Playground](https://immutive.github.io/StructuralView/playground/?edit=draft). Parcel 7 starts with a unit price of 5 and a quantity of 1. Watch the saved column as you work.

| Action | Draft | Saved total |
|---|---|---|
| Add 1 to both fields | Price 6 × quantity 2 gives 12. Two fields changed. | 5 |
| Enter 0 for quantity and press Tab | A valid integer outside the range 1–999 blocks saving. | 5 |
| Correct the quantity to 2 and save in memory | The accepted value becomes the new reference. The differences disappear. | 12 |

Reload to restart. The left arrow undoes the previous action. The right arrow redoes it. The first batch counts as one action. In generated forms, the circular arrow next to a field restores just that field to its saved value.

## Use the same key to edit and compare

Apply `GenerateStructureSchema` and `GenerateStructureEdits` to the [model](../examples/EditingDomain/Shipment.cs). The excerpts reproduce the [Blazor demo](../site/Playground/EditingDemo.razor). Release v0.4.0 does not include editing. Run the model checks below on main. To run the UI locally, follow the [site build instructions](../site/README.md).

```shell
dotnet run --project tests/EditingContracts -c Release -f net10.0
```

```csharp
var edit = Shipment.StructureSchema.BeginEdit(shipment);
edit.EnableHistory(20);
edit.EnableValidation();
edit.Batch(fields =>
{
    var row = fields.Parcels.ByKey(7);
    row.Quantity.Set(2);
    row.Price.Set(6m);
});
```

`ByKey(7)` identifies the parcel even if it moves. One batch creates one history entry but two differences. Select only the two inputs to exclude the calculated total.

```csharp
if (!edit.HasInvalidInput && edit.Problems.Count == 0 &&
    edit.TryBuild(out var candidate, out _))
{
    var row = Shipment.StructureFields.Parcels.ByKey(7);
    var view = Shipment.StructureSchema.Select(row.Quantity, row.Price);
    var changes = view.Compare(edit.Original, candidate).Changes;
    Console.WriteLine(changes.Count());
}
```

## Decide when to block a save

- **Input format**　Enter `-` for quantity. The draft holds the incomplete text separately from the last valid number. `HasInvalidInput` remains true until the text parses.
- **Business rules**　Declare the allowed quantity with the model’s `Range` attribute. For rules involving two fields, try [start and end times](https://immutive.github.io/StructuralView/playground/?case=50&value=33). See [validation before and after construction](design.md#validate-a-time-window).
- **External state**　Your application checks stock and concurrent updates. A successful `TryBuild` does not authorize a save. Supply the [save callback](design.md#editing-an-immutable-shipment) to `CommitAsync`. The model it accepts and returns becomes the new reference.

## Change the inputs or presentation

Enter 1e- in a parcel price in the [generated shipment editor](design.md). Switch languages, layout and input components, then follow the error to the original field without losing the incomplete input. [Open demo](https://immutive.github.io/StructuralView/playground/?edit=form)

Open Tokyo · HQ in the [address column](design.md#open-details-from-a-group-column) and change the floor from 2 to 4. One change appears even though the city and site stay the same. Move order 7 to the end. The open address still belongs to order 7. [Open demo](https://immutive.github.io/StructuralView/playground/?edit=address)

In [Save a field selection and compare a draft](../site/Playground/ComparisonDemo.razor), choose Administrator and save a favorite. The tab stores column choices for parcel 7, without the shipment values. Switch to Starter and remove the fee or restrict price. Restoring the favorite keeps the current view and explains the problem. Restore access and reload the favorite. Change price from 5 to 8 and compare with Standard. The difference disappears but the edit can still be saved. After saving, compare with At opening to see the change again. [Selection, permissions and comparison code](../site/Playground/ComparisonDemo.razor.cs) [Open demo](https://immutive.github.io/StructuralView/playground/?edit=compare)

In the [shipment session](../site/Playground/EditingDemo.razor), increase price and quantity together and undo both in one step. Enable the stock check. Quantity 12 exceeds stock and 7 permits saving after checking. Simulate a source update. The draft stays at 7 and saving stops. Discard and reload to see 4. [Open demo](https://immutive.github.io/StructuralView/playground/?edit=draft)

## Work across rows

In [Try editing](https://immutive.github.io/StructuralView/playground/?edit=grid), copy the sample, click the price of Pen and press Ctrl+V. The total changes from 16 to 22. Select the four cells by dragging or using Shift+arrows. Press Ctrl+C and paste into Excel as two rows and two columns. [Open demo](https://immutive.github.io/StructuralView/playground/?edit=grid)

[Edit a filtered table](design.md) in the Playground. Paste 8 and 2 into the first product to see both cells stay unchanged. Retry with 7 and 2 to update the detail and total together. [Open demo](https://immutive.github.io/StructuralView/playground/?edit=grid)

[Share the query](design.md#share-a-row-query-across-views) across pages. Sort by descending price and paste 5 and 30 into orders 8 and 7. Order 7 moves to the top and the total becomes 40. [Open demo](https://immutive.github.io/StructuralView/playground/?edit=address)

In the [10,000 parcels example](../site/Playground/GeneratedEditorDemo.razor), choose “Prices from 5001, highest first” and paste 31 and 42 into the first two prices. Both rows leave the table. Add one unit to tracked parcel 10000 and its subtotal becomes 62. Read-only mode blocks editing in both views and prevents saving. Unlock the shipment, review three changes and download the report. After a simulated failure, turn off the simulation and retry. Resetting a subsequent edit restores the subtotal of 62. This example saves in page memory. [Open demo](https://immutive.github.io/StructuralView/playground/?edit=large)

In the [virtualized catalog](../site/Playground/VirtualCatalog.razor), allow renaming and change P00001 to P00002. Both rows show an error. Type Box instead. Select the first and last articles to copy both, even when one is off screen. Replace just the first article. Box now belongs to ID 10001. The previous selection no longer points to it. [Business keys and incremental totals](../examples/EditingDomain/CatalogEditor.cs) [Open demo](https://immutive.github.io/StructuralView/playground/?edit=virtual)

## Share the data on Windows

To try the app without building it, open a successful main run in [Windows Playground](https://github.com/Immutive/StructuralView/actions/workflows/desktop-playground.yml?query=branch%3Amain). Sign in to GitHub, download `StructuralView-DesktopPlayground-win-x64` under Artifacts, extract the entire ZIP and start `DesktopPlayground.exe`. The Windows x64 .NET runtime is included. Both views edit the same data and save in memory. See `BUILD.txt` for the commit. Artifacts expire after 14 days. Anyone with write access can select main under Run workflow to rebuild. [Open demo](https://immutive.github.io/StructuralView/playground/?edit=local)

The [Windows Playground](../examples/DesktopPlayground/Program.cs) changes the shipment price from 5 to 12 in WinForms and reverts it to 5 in WPF. Set it to 9 programmatically and save. The next reset restores 9. Run this on Windows. Append ` -- --check` for the automated check.

```shell
dotnet run --project examples/DesktopPlayground -c Release
```

The Windows check also filters 10,000 parcels to 50. On a separate tab, changing the last parcel to a price of 1 removes it from both grids. The WPF slider can still edit the same parcel. Nested products use forms in both frameworks. Their depot and product keys distinguish two products numbered 7.

In the same example, select two rows of prices and quantities. Paste 12 and 3, then 8 and 4 as one rectangle in WPF. The first total in WinForms becomes 36. Replacing the last 4 with x rejects the entire paste. [Edit a rectangle in a Windows grid](design.md#edit-a-rectangle-in-a-windows-grid)
