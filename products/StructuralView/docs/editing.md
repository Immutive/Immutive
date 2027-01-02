# Edit an immutable value and validate it before saving

[日本語](editing.ja.md) · [All guides](README.md)

Edit a draft without changing the original model and review the differences before saving. You can also [validate an existing model](#validate-an-existing-model).

## Check the first change

Use the [public Playground](https://immutive.github.io/Immutive/StructuralView/playground/?tab=edit) to edit settings and try a rejected save. For the parcel examples below, run the [local editor](../site/Playground/EditingLab.razor) from `products/StructuralView`.

```sh
python -m pip install -r site/requirements.txt
python site/build.py --components
python -m http.server 8000 --bind 127.0.0.1 --directory artifacts/pages
```

Open `http://127.0.0.1:8000/playground/?edit=draft` in a browser. For the other examples, replace `?edit=draft` with the query shown in each table. Parcel 7 starts with a unit price of 5 and a quantity of 1. Watch the saved column as you work.

| Action | Draft | Saved total |
|---|---|---|
| Add 1 to both fields | Price 6 × quantity 2 gives 12. Two fields changed. | 5 |
| Enter 0 for quantity and press Tab | A valid integer outside the range 1–999 blocks saving. | 5 |
| Correct the quantity to 2 and save in memory | The accepted value becomes the new reference. The differences disappear. | 12 |

Reload to restart. The left arrow undoes the previous action. The right arrow redoes it. The first batch counts as one action. In generated forms, the circular arrow next to a field restores just that field to its saved value.

## Choose a package

Validation and the packages that depend on it require [Invariants 1.0.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.0.0) or later. Choose one model package. Add a UI package to the application if it needs controls.

| Task | Package | Main APIs |
|---|---|---|
| [Validate an existing value](#validate-an-existing-model) | `Immutive.StructuralView.Validation` | `[GenerateStructureSchema("shipment")]`, `Validate`, `StructureValidationResult`, `StructureViolation` |
| [Edit and validate](#use-the-same-key-to-edit-and-compare) | `Immutive.StructuralView.Editing` | `[GenerateStructureEdits]`, `BeginEdit`, `EditProblem`, `CommitAsync` |
| [Web forms](#change-the-inputs-or-presentation) and [tables](#work-across-rows) | `Immutive.StructuralView.Blazor` | `StructureEditor`, `EditorLayout<T>` |
| [Windows forms and tables](#share-the-data-on-windows) | `Immutive.StructuralView.Wpf` or `Immutive.StructuralView.WinForms` | Each provides `StructureEditor` and `StructureGrid`. |

Start with `[GenerateStructureSchema("shipment")]` on the model. Add `[GenerateStructureEdits]` only for editing. The generator detects `[StructureRule]` on [`DeliveryWindow`](../examples/EditingDomain/Shipment.cs) in the same project. For a row type defined in another project, you can request generation there with [`[GenerateStructureValidation]`](design.md#validate-a-time-window).

## Validate an existing model

Suppose an import contains a quantity of zero. In the [model](../examples/EditingDomain/Shipment.cs), `Range` on `Parcel.Quantity` allows 1–999. Call `Validate` once to display the issue in English and Japanese without starting an edit session.

To run this on main, create a .NET 10 console app with a project reference to [EditingDomain](../examples/EditingDomain/EditingDomain.csproj). This sample model also supports the editing example below. Paste the C# into `Program.cs` and run `dotnet run`.

```csharp
using System.Globalization;
using EditingDomain;
using Immutive.StructuralView;

var ja = CultureInfo.GetCultureInfo("ja-JP");
var en = CultureInfo.GetCultureInfo("en-US");
var shipment = new Shipment(new(10, 20), [new(7, 5m, 1)], 5m, null);
var incoming = shipment with { Parcels = [shipment.Parcels[0] with { Quantity = 0 }] };
var result = Shipment.StructureSchema.Validate(incoming);
foreach (var issue in result.Issues)
{
    Console.WriteLine(issue.GetMessage(ja));
    Console.WriteLine(issue.GetMessage(en));
}
```

```text
数量は1～999の範囲で指定してください。
Quantity must be between 1 and 999.
```

**Show one issue in two languages.** Apply `[StructureDisplayResource(typeof(ShipmentText))]` to a [model](../examples/EditingDomain/Shipment.cs). Set a default with `[assembly: StructureDisplayResource(typeof(ShipmentText))]` and override it on individual types. Use matching keys in the [neutral](../examples/EditingDomain/ShipmentText.resx) and [Japanese](../examples/EditingDomain/ShipmentText.ja.resx) files.

| Use | Resource key | English example |
|---|---|---|
| Label | `Parcel_Quantity` | Quantity |
| Property attribute | `Parcel_Quantity_Range` | {0} must be between {1} and {2}. |
| Error or warning across fields | `DeliveryWindow_InvalidRange` | End must follow start |

`Range` receives the label, minimum and maximum. Rules use `Code` or the method name. Customize labels with `KeyPattern` or `StructureDisplayResourceKey`. Validation uses the type, member and attribute name without the Attribute suffix, or the type and rule code. Explicit DataAnnotations resource settings take precedence. Missing translations fall back to `Message`.

`GetMessage` also works on individual `EditProblem` values without revalidating. Set End to 10 in the form (`?edit=form`) and switch languages. For built-in controls such as Save, configure `StructureLabels.ResourceResolver` (key `EditorLabels.Save`). Pass `Labels` and `Language` to Blazor or `labels` and `language` to the Windows factories. The [form example](../site/Playground/GeneratedEditorDemo.razor) uses [shared keys](../src/Inputs/EditorText.cs) and separates UI language from number formatting. Check for [missing translations](display-defaults.md) with `schema.GetMissingTranslations(ja, includeValidation: true)`.

**Check the words your app supplies.** Pass the [additional keys](../tests/EditingContracts/Program.cs) for actions, reports and dynamic messages to `GetMissingTranslations`. For example, check `EditorLabels.Save` for your own save button. An audit for `ja-JP` can flag a missing local entry even when the UI finds its parent `ja` translation. If the resolver returns `null` for `EditorLabels.DraftChanges`, the report uses its built-in title. The schema cannot infer which keys your callback will request.

## Use the same key to edit and compare

Append the next two C# blocks to `Program.cs` to reproduce the [Blazor demo](../site/Playground/EditingDemo.razor). Start from the saved `shipment`, change both fields in a batch, then enter 0 for quantity and correct it to 2. `BeginEdit` validates the declared rules by default.

```csharp
var edit = Shipment.StructureSchema.BeginEdit(shipment);
edit.EnableHistory(20);
edit.Batch(fields =>
{
    var row = fields.Parcels.ByKey(7);
    row.Quantity.Set(2);
    row.Price.Set(6m);
});

var quantity = edit.Fields.Parcels.ByKey(7).Quantity;
quantity.Set(0);
Console.WriteLine(edit.Validation!.Issues.Single().GetMessage(ja));
quantity.Set(2);
```

`ByKey(7)` identifies the same parcel after reordering. Select only price and quantity to see two changes, excluding the calculated total. The in-memory save callback accepts the candidate as supplied. After saving, the original `shipment` still has a total of 5. The new reference in the session has a total of 12.

```csharp
if (!edit.HasInvalidInput && edit.Problems.Count == 0 &&
    edit.TryBuild(out var candidate, out _))
{
    var row = Shipment.StructureFields.Parcels.ByKey(7);
    var view = Shipment.StructureSchema.Select(row.Quantity, row.Price);
    Console.WriteLine(view.Compare(edit.Original, candidate).Changes.Count());

    if (await edit.CommitAsync((updated, _) => Task.FromResult<Shipment?>(updated)))
        Console.WriteLine($"{shipment.Parcels[0].Total} → {edit.Original.Parcels[0].Total}");
}
```

```text
数量は1～999の範囲で指定してください。
2
5 → 12
```

To defer validation while entering a draft, use `BeginEdit(shipment, validation: false)` and call `edit.EnableValidation()` when ready. To run the UI locally, follow the [site build instructions](../site/README.md).

## Decide when to block a save

- **Input format**　Enter `-` for quantity. The draft holds the incomplete text separately from the last valid number. `HasInvalidInput` remains true until the text parses.
- **Business rules**　Declare the allowed quantity with the model’s `Range` attribute. For rules involving two fields, try [start and end times](../site/Scenarios/Case50.cs). See [validation before and after construction](design.md#validate-a-time-window).
- **External state**　Your application checks stock and concurrent updates. A successful `TryBuild` does not authorize a save. Supply the [save callback](design.md#editing-an-immutable-shipment) to `CommitAsync`. The model it accepts and returns becomes the new reference.

**Correct an incomplete price.** Change the price from `5m` to `6m`, type `-`, then enter `6.00`. The error clears. The default comparer treats the two prices as equal, so the draft keeps `6m`, just as it would if you entered `6.00` directly after `6`. If the number of decimal places matters, use [`WithComparer`](../tests/EditingContracts/Program.cs) to distinguish `6.00m` from `6m`.

**Retry a failed write.** The [file example](../examples/EditingStorage/ShipmentFile.cs) uses `await edit.CommitAsync(store.SaveAsync)`. The application writes a separate file in the same directory before replacing the saved JSON. An I/O error leaves the draft available for retry. The [executable check](../tests/EditingContracts/ShipmentStorage.cs) reopens all 10,000 parcels and checks their original order even after the edited rows disappear from a filtered view. The sample assumes one writer. A shared store needs its own concurrency and authorization checks.

## Change the inputs or presentation

| Try it | What to look for | C# and design |
|---|---|---|
| Change input controls (`?edit=form`) | Enter `1e-` for a price. The incomplete text survives a change of language or controls. | [Generated form](design.md#generate-a-blazor-editor) |
| Open details from a table (`?edit=address`) | Change the floor in Tokyo · HQ from 2 to 4. The summary stays the same but one change remains. | [Group column](design.md#open-details-from-a-group-column) |
| Increase a quantity (`?edit=address`) | Enter `1x` for order 7 and press Tab. Add one to order 8 and undo that change. Order 7 keeps `1x`. Correct it to `2147483646` and add one. The button becomes disabled at `2147483647`. | [Order buttons](../site/Playground/GeneratedEditorDemo.razor) |
| Correct an out-of-range total (`?edit=address`) | Reset the orders. Enter `79228162514264337593543950335` as the price of order 8. Its quantity is 2, so the total reads **Total out of range**. Change the price to `25` to see **60** across both orders. | [Order total](../site/Playground/GeneratedEditorDemo.razor) |
| Switch the comparison baseline (`?edit=compare`) | A price of 8 matches Standard. It still differs from the saved price of 5. | [Comparison](../site/Playground/ComparisonDemo.razor.cs) |
| Check stock (`?edit=draft`) | Enable stock checks. Quantity 12 exceeds stock, and 7 allows saving. Simulate an external update to block saving again. | [Async validation](../site/Playground/EditingDemo.razor) |
| Change insurance and service (`?edit=options`) | Review shows both changes. | [Form setup](../site/Playground/GeneratedEditorDemo.razor) |

## Work across rows

**Undo one deletion at a time.** Start with parcels 7, 8 and 9 in that order. Delete 7 and 8, then call `Revert(8)`. Parcel 8 returns before 9 while 7 stays deleted. Call `Revert(7)` to restore the original order. If there were no other edits, `HasChanges` is now `false`.

| Try it | What to look for | C# and design |
|---|---|---|
| Paste a range (`?edit=grid`) | Copy the sample and paste at the price of Pen. The total goes from 16 to 22. From the initial state, pasting price 8 and fee 2 together changes neither. | [Permissions and batch updates](design.md#editing-a-filtered-table) |
| Check subtotals by depot (`?edit=grid`) | From the initial state, duplicate Pen. Open **Permissions, delivery and filters** and select **Group by depot**. Depot 1 shows 3 rows totaling 18 on both pages. All 4 rows, including depot 2, total 22. Filter by product name Pen to see 2 rows totaling 12. | [Totals across pages](../site/Playground/ProductGrid.razor) |
| Correct a depot price (`?edit=grid`) | Open **Edit a table inside a depot row**. Set the price of product 7 in depot 1 to `79228162514264337593543950335`. The total is out of range. Set the price to 25 to see a total of 32. | [Nested tables](../site/Playground/NestedEditorDemo.razor) |
| Retry a rejected save (`?edit=grid`) | Open **Edit a table inside a depot row** and select **Check fees by depot**. In the second table, open Products for depot 2 and set the fee for product 9 to 28. Products 7 and 9 in that depot show errors. Correct it to 27, select **Reject save** and save. Only depot 1 is saved. The table for depot 2 reopens with 27 in the draft. Clear **Reject save** and save both depots. | [Correction and retry](../site/Playground/NestedTotals.razor) |
| Keep the table view (`?edit=address`) | Set the price filter to `>=15`. Save the view, reload the tab and restore it. The total returns to 40. | [Save and restore grid settings](grid-layout.md) |
| Filter 10,000 rows (`?edit=large`) | Sort prices from 5001 highest first. Set the first price to 31. Parcel 10000 leaves the table. Add one unit to it to see a subtotal of 62. | [Tracking a row](design.md#share-a-row-query-across-views) |
| Correct a parcel subtotal (`?edit=large`) | Load the parcels and track parcel 1. Set its price to `79228162514264337593543950335` and select **Add one unit**. At quantity 2, the cell shows **—** and the tracked subtotal reads **Subtotal out of range**. Set the price to `25` to see **50** in both places. | [Parcel calculation](../examples/EditingDomain/Shipment.cs) |
| Find duplicate codes (`?edit=virtual`) | Allow renaming and set the first code to P00002. Two errors appear. Change the code to Box to clear both. | [Off-screen rows](design.md#edit-off-screen-rows) |

If a parcel subtotal exceeds the `decimal` range, the table clears any sort or filter on **Total**. Other columns keep their settings. You can sort or filter by **Total** again after correcting the price or quantity.

## Share the data on Windows

The [Windows Playground](../examples/DesktopPlayground/Program.cs) changes the shipment price from 5 to 12 in WinForms and reverts it to 5 in WPF. Enter 9 and choose **Save shipment in memory**. After another edit, **Reset shipment** restores 9. Run this on Windows. Append ` -- --check` for the automated check.

```shell
dotnet run --project examples/DesktopPlayground -c Release
```

**Test two rows.** In the shipment grid, copy the prices and quantities for both rows into Excel. Change them to 12 and 3, then 8 and 4. Paste the rectangle starting at the first price. Both views should show totals of 36 and 32. Try 13 and 5, then 9 and `x`. All four cells should keep their previous values. Compare **Read-only price** with **Block price copying**. [Edit a rectangle in a Windows grid](design.md#edit-a-rectangle-in-a-windows-grid)

**Open a detail.** In the orders grid, open an address and change **Address access**. `ReadOnly` keeps the detail open for viewing. `Disabled` closes it. `Hidden` also removes the column. **Block site copying** omits the site from the summary. In Blazor, set `EditorLayout<T>.Tabs = false` to open a child table in its parent cell and edit the rows belonging to that parent. The [Windows check](../examples/DesktopPlayground/Program.cs) distinguishes product 7 in two depots by both keys.

**Follow one parcel through a filter.** Open **10,000 parcels**. Both grids show the 50 highest prices above 9,950. Paste the valid rectangle from the first step at the top of the grid. The two edited rows leave the view. On the **Price** tab, set parcel 10000 to 13. With **Reject save** checked, try **Save temporary file**. Clear the checkbox and retry. Change the price again and choose **Revert**. The price returns to 13. Closing this window deletes the temporary copy.
