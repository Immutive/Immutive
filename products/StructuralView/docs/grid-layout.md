# Keep a Blazor table view across reloads

[日本語](grid-layout.ja.md)

Restore the columns and filters of an order table while keeping the current draft.

## Restore a view in the same tab

Open **Edit a draft → Edit an address** in the [Playground](../site/Playground/GeneratedEditorDemo.razor). Open the Price column menu, enter `>=15` and set the width to 248 pixels. The total across all pages changes from 50 to 40. Choose **Save view in this tab**, then reload. The total starts at 50. Choose **Restore view** to get 40 and the saved width back.

**Reset table view** resets the active grid. You can still restore the saved view. **Delete saved view** removes the copy from this tab and leaves the active grid alone.

## Use it from a host

Use the [Deliveries model](../examples/EditingDomain/Shipment.cs) and the [order editor](../site/Playground/GeneratedEditorDemo.razor). The editor gets the `deliveries` session and an `EditorLayout<Deliveries>` whose `RowViews` contains the same `orders` object across renders. Capture the component using `@ref="orderEditor"`. Call these methods from the host after rendering.

```csharp
string? json = orderEditor.SaveGridLayout(orders);
```

If no columns are available, the result is `null`. Keep any previous copy and retry when rows are available. The host chooses the storage location. The demo uses `sessionStorage` only on request. To restore into another session, pass the saved JSON explicitly to its rendered editor and matching view.

```csharp
if (json != null)
{
    var skipped = orderEditor.RestoreGridLayout(orders, json);
    foreach (var (columnId, setting) in skipped)
        Console.WriteLine($"{columnId} {setting}");
}
```

An empty result means all settings were applied. A null column ID means the document or table could not be applied. Otherwise, each result identifies a saved column and a skipped setting. The editor applies the other settings in one update. The returned IDs come from the document. Treat them as untrusted input.

## What the host should check

- Scope the saved copy by user, screen, table and, for a child table, parent identity. **Filters may contain personal data.** Protect the copy, restrict access and clear it on sign-out. Authenticate and authorize access to the underlying data separately.
- The editor checks the format version, schema ID, table ID, column IDs, storage types and current permissions. New columns keep their slots. Use stable field IDs. Change the host's storage key if a unit or other meaning changes under the same ID and type.
- The grid restores input column order within each band, widths, visibility and one top-level pin, plus sort and group priorities and accepted column filters. A hidden column may still filter the result. A copy restriction on even one included row disables queries on that column. A locked column layout blocks changes to the arrangement.
- Filter operands use the saved input culture by name. Use standard cultures and unambiguous dates. Custom culture overrides are outside the document.
- Rows, edits, cell selections, current page and collapsed groups stay out of the document. Restoring replaces the header conditions and expands groups. The host's base query and cross-column search remain subject to current access. Reselect a cell range after changing the view.
