# WinForms · Generate a form and a data grid

`Immutive.StructuralView.WinForms` generates a `UserControl` for a cart and a `DataGridView` for its items. Already have your own controls? [Use Editing directly](../editing/#integrate).

## Edit once and see both controls update {#screen}

Enable [editing code generation on Cart](#start). Pass both controls the same session and tell the grid which list to show.

{{code:winformsBind}}

Change Pen’s quantity **3 → 9** and Paper’s **5 → 0** in the form. Both controls show the new quantities and flag Paper’s range error. The original cart still holds 3 and 5.

![Native Windows Forms editor above a DataGridView. Pen shows 9, Paper shows 0 with a red error icon and both have Restore buttons.]({{base}}assets/winforms.png)

**Restore** beside Paper resets it to 5 and clears the error in both views. Pen stays at 9.

On Windows, unzip [this version’s source]({{repozip}}). From the root, use the SDK in `global.json` and the .NET 10 Desktop Runtime.

```sh
dotnet run --project website/ui/Desktop -- --winforms
```

Before restoring, pass the issue from `session.Problems` to [`grid.TryReveal(issue)`](../api/winforms-structuregrid/#member-tryreveal). If the grid cannot reveal a filtered-out row, try [`editor.TryReveal(issue)`](../api/winforms-structureeditor/#member-tryreveal) on the form. A corrected, disabled or hidden target can return `false`. Summarize unreachable or global issues within the user’s permissions.

## Define the cart and place the controls {#start}

Target `net10.0-windows`, enable `UseWindowsForms` and reference `Immutive.StructuralView.WinForms`. Only the sample needs both Windows UIs. In a separate model project, use Editing and the Core generator [at the same version](../guide/#packages).

{{code:desktopModel}}

Import `Immutive.StructuralView.WinForms` as in [WinFormsDemo.cs]({{github}}/website/ui/Desktop/WinFormsDemo.cs). After [creating the controls](#screen), dock the grid below the form.

{{code:winformsPanel}}

Call `Application.Run(window)` in the same `using` scope at startup. In an existing form, add the controls to a panel’s `Controls` collection in the order shown.

## Adjust inputs and messages {#layout}

The form stacks groups and keyed rows in a scrollable `FlowLayoutPanel`. A non-nullable `bool` like `Express` gets a checkbox. `Quantity` gets a text box. Keys, calculated values and types without a parser are read-only. The grid uses text cells for scalar values.

| Input | What to check |
|---|---|
| `x` | `session.HasInvalidInput` is true. The text stays available for correction. |
| `0` | Conversion succeeds. Check `session.Problems`, the field’s `AccessibleDescription` and the cell’s `ErrorText` and `ToolTipText`. |

- **Custom input** — The factory has no per-field templates. Hide the generated field with `access`, connect a `NumericUpDown` to the same draft, call `session.Fields.Items.ByKey(1).Quantity.Set(6)` and refresh on `session.Changed`.
- **Access** — Pass [edit and copy restrictions](../ui/#access) via `access` to each view. Parent restrictions apply. Call `session.Refresh()` when an external condition changes.
- **Language** — Use `culture` for conversion, `language` for UI text and `labels` for overrides like `EditorLabels.Paste`. The sample hardcodes its range message in English. Use [validation resources](../validation/#messages) for translations.

## Filter rows or show group columns {#views}

| What the grid needs | StructureGrid method |
|---|---|
| Draft order, no group columns | [`Create`](../api/winforms-structuregrid/#member-create) |
| Draft order, one cell per address | [`CreateWithGroups`](../api/winforms-structuregrid/#member-createwithgroups) with a summary column per direct group |
| Filter, sort or group rows | [`CreateView`](../api/winforms-structuregrid/#member-createview) with a `RowView`. Pass `[]` for no group columns or [`[column]` to summarize each address](#groups). |

Place `filtered` in a second panel. It groups positive quantities after sorting highest first. Group order follows first appearance.

{{code:winformsView}}

| Draft in storage order | Filtered grid | Paper’s error |
|---|---|---|
| Pen 9, Paper 0 | Bulk · Pen | Still in the session |
| [Paste 6 and 4](#clipboard) | Bulk · Pen, Standard · Paper | Cleared |

Edits refresh the query without reordering the draft. Header sorting is disabled. Test your row count as there is no paging.

### Combine a row filter with an address column {#groups}

In [Addresses.cs]({{github}}/website/ui/Desktop/Addresses.cs), use `session.GroupColumn` to summarize the address. Pass the column to `CreateWithGroups` for draft order or to `CreateView` with a `RowView` to filter `Orders.Rows`.

<details><summary>Show the order model, summary column and copy policy</summary>
{{code:desktopAddress}}
{{code:desktopSummary}}
</details>

**Tokyo and Kyoto** in draft order

{{code:winformsGroup}}

**Kyoto only** after filtering

{{code:desktopCity}}

{{code:winformsCity}}

Import `Immutive.StructuralView.Editing` for `Policy`. The site is visible in details. Copying it is blocked, so the supplied `text` function returns `null` for HQ and Branch. Only cities appear in the summaries. Omitting the address column here raises `NotSupportedException`.

Click the group cell, press Enter or call [`forms.OpenCurrentGroup()`](../api/winforms-structuregrid/#member-opencurrentgroup). The grid owns the detail editor in a separate form. It counts changes since opening. Closing it keeps the draft. A regular cell returns `null`.

For nested lists, create the grid for the outer list. Enter opens a child grid **in its parent cell**, with its own selection and inherited restrictions. Finish editing and press Esc to return.

To run the filter and address checks, replace `--winforms` in the [sample command](#screen) with `--capture artifacts/screens`.

## Paste two quantities and extend the menu {#clipboard}

In the original grid, finish editing and select Pen’s Quantity. Ctrl+C and Ctrl+V use the system clipboard. The same operations in code work without it.

| Call | Result |
|---|---|
| [`grid.CopySelection()`](../api/winforms-structuregrid/#member-copyselection) | `"9"` for the screenshot, `null` for a disjoint or restricted selection |
| [`grid.PasteSelection("6\r\n4")`](../api/winforms-structuregrid/#member-pasteselection) | [`PasteResult`](../api/editing-pasteresult/) is `Applied`. Both views show 6 and 4, and the error clears. |

Paste starts at the top left and applies the source once. Keys, summary columns, out-of-bounds cells and conversion or validation failures reject the entire paste. Select again after rows or columns move.

Right-click outside the selection to start a new one. To add a reset alongside Copy, Paste and SelectAll, extend `ContextMenuStrip`.

{{code:winformsMenu}}

## Dispose the controls when the form closes {#lifetime}

Create, update and dispose controls on the UI thread. Use `Control.InvokeAsync` for background results.

- **Disposing the form** also disposes its child controls and releases their session subscriptions.
- **Replacing a control** requires calling `Dispose()` on the removed control.
- **In either case**, unsubscribe handlers the app added.

The app must finish input, authorize and [save the candidate](../editing/#commit). The [two-UI sample]({{github}}/examples/DesktopPlayground/Program.cs) demonstrates shared editing in memory.
