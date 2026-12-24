# WPF · Generate a form and a data grid

`Immutive.StructuralView.Wpf` generates a `UserControl` for a cart and a `DataGrid` for its items. Already have your own controls? [Use Editing directly](../editing/#integrate).

## Edit once and see both controls update {#screen}

Enable [editing code generation on Cart](#start). Pass both controls the same session and tell the grid which list to show.

{{code:wpfBind}}

Change Pen’s quantity **3 → 9** and Paper’s **5 → 0** in the form. Both controls show the new quantities and flag Paper’s range error. The original cart still holds 3 and 5.

![WPF form and grid. Pen is highlighted as changed to 9. Paper is marked with an exclamation point at 0 and requires 1 to 99.]({{base}}assets/wpf.png)

**Restore** beside Paper resets it to 5 and clears the error in both views. Pen stays at 9.

On Windows, unzip [this version’s source]({{repozip}}). From the root, use the SDK in `global.json` and the .NET 10 Desktop Runtime.

```sh
dotnet run --project website/ui/Desktop -- --wpf
```

Before restoring, pass the issue from `session.Problems` to [`grid.TryReveal(issue)`](../api/wpf-structuregrid/#member-tryreveal). If the grid cannot reveal a filtered-out row, try [`editor.TryReveal(issue)`](../api/wpf-structureeditor/#member-tryreveal) on the form. A disabled grid or input returns `false`. A hidden or corrected target can also return `false`. When there is room, the form scrolls the field name and its state markers into view with the input. Summarize unreachable or global issues within the user’s permissions.

## Define the cart and place the controls {#start}

Target `net10.0-windows`, enable `UseWPF` and reference `Immutive.StructuralView.Wpf`. Only the sample needs both Windows UIs. In a separate model project, use Editing and the Core generator [at the same version](../guide/#packages).

{{code:desktopModel}}

Import `Immutive.StructuralView.Wpf` as in [WpfDemo.cs]({{github}}/website/ui/Desktop/WpfDemo.cs). Declare `using W = System.Windows.Controls;`. After [creating the controls](#screen), dock the grid below the form.

{{code:wpfPanel}}

Set `window.Content = panel` and call `window.ShowDialog()` inside the same `using` scope. In existing XAML, host each control in a `ContentControl` until the window closes.

## Adjust inputs and messages {#layout}

A `StackPanel` inside a scroll viewer stacks groups and keyed rows. A non-nullable `bool` like `Express` gets a checkbox. `Quantity` gets a text box. Keys, calculated values and types without a parser are read-only.

| Input | What to check |
|---|---|
| `x` | `session.HasInvalidInput` is true. The text stays available for correction. |
| `0` | Conversion succeeds. Check `session.Problems`, automation help text and cell tooltips. |

- **Custom input** — The factory has no per-field templates. Hide the generated field with `access`, connect a picker to the same draft, call `session.Fields.Items.ByKey(1).Quantity.Set(6)` and refresh on `session.Changed`.
- **Access** — Pass [edit and copy restrictions](../ui/#access) via `access` to each view. Parent restrictions apply. Call `session.Refresh()` when an external condition changes.
- **Language** — Use `culture` for conversion, `language` for UI text and `labels` for overrides like `EditorLabels.Copy`. The sample hardcodes its range message in English. Use [validation resources](../validation/#messages) for translations.

## Use the host palette and templates {#theme}

Set brushes on the [panel holding both controls](#start). With Pen at 9 and Paper at 0, the field labels and unselected cells show the change and error brushes respectively. You can replace the brushes while the window is open.

{{code:wpfTheme}}

- **Normal and selected cells.** Each column bases its style on `grid.CellStyle` or the implicit `DataGridCell` style. A custom template should display `Background` and expose selection and keyboard focus. Implicit `TextBox` and `CheckBox` styles apply to form inputs.
- **State priority.** Unselected cells and field labels use the first applicable background in error, warning, change order. The defaults are MistyRose, PeachPuff and LemonChiffon. Cell tooltips and automation help retain original values and diagnostics. High contrast at creation skips these highlights. Labels and diagnostics inherit the editor’s `Foreground` unless a style sets their own colour.
- **Scope.** The parent panel reaches the form, grid and inline tables in its tree. Add a dictionary to `grid.Resources.MergedDictionaries` to share it with the separate detail window and built-in menu. Use `Application.Resources` for application-wide styles. Changing a style or brush needs no `session.Refresh()`.

In the [Windows Playground]({{github}}/examples/DesktopPlayground/Appearance.cs), check the title for the current DPI and Windows contrast setting. Type `1e-` in Price. Switch between System, Dark and Custom and toggle **Text 150%**. Tab back to the field and check visible focus and whether Narrator announces the name and input error. After changing Windows display scaling or contrast themes, restart the app and repeat. Check contrast, focus and screen reader output with your own templates or third-party themes.

## Filter rows or show group columns {#views}

| What the grid needs | StructureGrid method |
|---|---|
| Draft order, no group columns | [`Create`](../api/wpf-structuregrid/#member-create) |
| Draft order, one cell per address | [`CreateWithGroups`](../api/wpf-structuregrid/#member-createwithgroups) with a summary column per direct group |
| Filter, sort or group rows | [`CreateView`](../api/wpf-structuregrid/#member-createview) with a `RowView`. Pass `[]` for no group columns or [`[column]` to summarize each address](#groups). |

Place `filtered` in a second panel. It groups positive quantities after sorting highest first. Group order follows first appearance.

{{code:wpfView}}

| Draft in storage order | Filtered grid | Paper’s error |
|---|---|---|
| Pen 9, Paper 0 | Bulk · Pen | Still in the session |
| [Paste 6 and 4](#clipboard) | Bulk · Pen, Standard · Paper | Cleared |

Edits refresh the query without reordering the draft. For large lists, limit the rows shown with `RowView` and combine related writes with [`session.Batch`](../editing/#history) so each grid refreshes once. Even a single edit can reevaluate every row. The grid has no built-in paging. The [Windows example]({{github}}/examples/DesktopPlayground/MeasureDesktop.cs) measures a single edit, 50 edits in one batch and a theme switch for 50 and 10,000 rows. It reports elapsed time and UI thread allocations for both controls together.

Reuse the [RowView](../editing/#grid) passed to `CreateView` for summaries. Click or tap a sortable column header to cycle through ascending, descending and unsorted. UI Automation clients can use `Invoke` on the same header. Hold Shift to add a sort key. Right-click or press Alt+Down to open the column menu.

- If the heading is clipped, check **Clear sort** in the menu. For example, `↓1 Descending` marks the first key and `↑2 Ascending` the second.
- For a numeric column, apply `>=6`, then try `bad`. The previous filter stays active and the menu shows the error. Replace the selected text and press Enter to retry.
- Add a grouping level, then collapse a group from the row header. The next section covers a separate use of groups as summary cells.

To edit in other units, pass [`conversions: units`](../editing/#units) when creating the form and grid. The [Windows example]({{github}}/examples/DesktopPlayground/UnitViews.cs) stores 2.25 seconds as 2,250 milliseconds and checks paste rejection and undo.

### Combine a row filter with an address column {#groups}

In [Addresses.cs]({{github}}/website/ui/Desktop/Addresses.cs), use `session.GroupColumn` to summarize the address. Pass the column to `CreateWithGroups` for draft order or to `CreateView` with a `RowView` to filter `Orders.Rows`.

<details><summary>Show the order model, summary column and copy policy</summary>
{{code:desktopAddress}}
{{code:desktopSummary}}
</details>

**Tokyo and Kyoto** in draft order

{{code:wpfGroup}}

**Kyoto only** after filtering

{{code:desktopCity}}

{{code:wpfCity}}

Import `Immutive.StructuralView.Editing` for `Policy`. The site is visible in details. Copying it is blocked, so the supplied `text` function returns `null` for HQ and Branch. Only cities appear in the summaries.

Hide an input column from its header menu and show it again from another column. Set `CanUserReorderColumns` to `false` to prevent reordering and hiding. Each grid retains its own widths and order. Clipboard operations follow the visible columns in display order. If no rows match, use Alt+Down to clear the filter.

To sort by city, use `CreateView` with a `RowView` and an empty column list `[]`. The native control gives each column its own header, so the address label appears above both City and Site. Set `Header` to a string to rename a column or flatten its header. The [header example]({{github}}/examples/DesktopPlayground/GridHeaders.cs) sorts by city and edits only the first matching order. Without a `RowView`, omitting the address summary raises `NotSupportedException`.

Click the group cell, press Enter or call [`wpf.OpenCurrentGroup()`](../api/wpf-structuregrid/#member-opencurrentgroup). The grid owns the detail editor in a separate window. It counts changes since opening. Closing it keeps the draft. A regular cell returns `null`.

For nested lists, create the grid for the outer list. Enter opens a child grid **in its parent cell**, with its own selection and inherited restrictions. Finish editing and press Esc to return.

To run the filter and address checks, replace `--wpf` in the [sample command](#screen) with `--capture artifacts/screens`.

## Paste two quantities and extend the menu {#clipboard}

In the original grid, finish editing and select Pen’s Quantity. Ctrl+C and Ctrl+V use the system clipboard. The same operations in code work without it.

| Call | Result |
|---|---|
| [`grid.CopySelection()`](../api/wpf-structuregrid/#member-copyselection) | `"9"` for the screenshot, `null` for a disjoint or restricted selection |
| [`grid.PasteSelection("6\r\n4")`](../api/wpf-structuregrid/#member-pasteselection) | [`PasteResult`](../api/editing-pasteresult/) is `Applied`. Both views show 6 and 4, and the error clears. |

Paste starts at the top left and applies the source once. Keys, summary columns, out-of-bounds cells and conversion or validation failures reject the entire paste. Select again after rows or columns move.

Right-click outside the selection to start a new one. To add a reset alongside Copy, Paste and SelectAll, extend `ContextMenu`.

{{code:wpfMenu}}

## Dispose the controls when the window closes {#lifetime}

Create, update and dispose controls on the UI thread. Use `Dispatcher.InvokeAsync` for background results.

- **Modal** — Keep the `using` scope open until `ShowDialog()` returns.
- **Modeless** — On `Closed`, detach your event handlers and call [`editor.Dispose()`](../api/wpf-structureeditor/#member-dispose) and [`grid.Dispose()`](../api/wpf-structuregrid/#member-dispose). Ending the scope after `Show()` detaches them too soon.

The app must finish input, authorize and [save the candidate](../editing/#commit). The [two-UI sample]({{github}}/examples/DesktopPlayground/Program.cs) demonstrates shared editing in memory.
