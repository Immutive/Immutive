# WPF · Generate a form and a data grid

`Immutive.StructuralView.Wpf` turns one [Editing](../editing/) session into a WPF `UserControl` and a `DataGrid`. Use the form to edit a whole object or the grid to compare rows and paste a range. Pass the same session to both to keep input, errors and original values in sync without writing a second mutable view model.

## See an edit in two places {#screen}

In the form, change Pen’s quantity from **3 to 9** and Paper’s from **5 to 0**. The WPF controls below show the resulting draft. The original cart still holds 3 and 5.

![WPF form and grid. Pen is highlighted as changed to 9. Paper is marked with an exclamation point at 0 and requires 1 to 99.]({{base}}assets/wpf.png)

**Restore** next to Paper returns it to 5 and clears its error in both views. Pen stays at 9. To reproduce the screen on Windows, unzip the [source for this version]({{repozip}}), use the SDK in `global.json` and the .NET 10 Desktop Runtime, and run the [desktop project]({{tree}}/website/ui/Desktop) from the repository root.

```sh
dotnet run --project website/ui/Desktop -- --wpf
```

For the range error in `session.Problems`, try [`grid.TryReveal(issue)`](../api/wpf-structuregrid/#member-tryreveal) and then [`editor.TryReveal(issue)`](../api/wpf-structureeditor/#member-tryreveal) if the row is filtered out. The grid can open a detail. A corrected, hidden or disabled target can return `false`. Provide a permission-aware summary for unresolved or global issues.

## Put both controls in a window {#start}

Target `net10.0-windows` with `UseWPF` enabled. Reference `Immutive.StructuralView.Wpf` in the UI project. A separate model project can reference Editing and use the generator from Core. Only the comparison project above needs both Windows UI libraries. See [project references and versions](../guide/#packages).

{{code:desktopModel}}

In [WpfDemo.cs]({{github}}/website/ui/Desktop/WpfDemo.cs), import `Immutive.StructuralView.Wpf` and declare `using W = System.Windows.Controls;`. The [form](../api/wpf-structureeditor/#member-create) walks the session’s fields. The [grid](../api/wpf-structuregrid/#member-create) needs the typed repeat to choose its rows.

{{code:wpfBind}}

Set `window.Content = panel` and call `window.ShowDialog()` inside the `using` scope. The grid docks at the bottom. The form takes the remaining space. In an existing XAML view you can put the controls in separate `ContentControl` hosts and retain them until the window closes.

## Control the layout, inputs and messages {#layout}

- The form uses a scrollable stack with group and row headings. `Express` becomes a checkbox because it is a non-nullable `bool`. `Quantity` gets a text box. The row key `Id`, calculated fields and types without a supported parser are read-only.
- To replace one field with a picker, hide its generated input with `access` and [bind your own WPF control](../editing/#permissions) to the same draft. For example, write a selected quantity with `session.Fields.Items.ByKey(1).Quantity.Set(6)` and refresh your control on `session.Changed`. The native factory has no per-field template option.
- Use [`EditAccess`](../api/editing-editaccess/) to distinguish `ReadOnly`, `Disabled` and `Hidden`. Set `AllowCopy: false` separately to block copying. Apply the policy to every relevant view and call `session.Refresh()` after an external change. Parent restrictions still apply.
- `culture` controls conversion, `language` selects UI text and `labels` can override resources such as `EditorLabels.Copy`. The literal English range message comes from this model. Use [validation resources](../validation/#messages) for localized diagnostics.

A number outside the range produces a validation issue. Unparseable text such as `x` stays available for correction and sets `session.HasInvalidInput`. Check that flag alongside `session.Problems`. WPF exposes field messages through automation help text and grid tooltips.

## Choose rows or open details {#views}

| Need | Factory | Effect |
|---|---|---|
| Regular rows | [`Create`](../api/wpf-structuregrid/#member-create) | Show the repeat in draft order. |
| One cell for a group of fields | [`CreateWithGroups`](../api/wpf-structuregrid/#member-createwithgroups) | Provide a summary column for each direct group in the row. |
| Filter, sort or group rows | [`CreateView`](../api/wpf-structuregrid/#member-createview) | Supply a row query and optionally group columns. Use `[]` when there are none. |

To show positive quantities in a second grid, attach `filtered` to another host. The built-in WPF column sort is disabled. This query groups the sorted rows by the first occurrence of each label and leaves storage order intact.

{{code:wpfView}}

With 9 and 0 only Pen appears, under Bulk. The error on Paper still affects the session. After [pasting 6 and 4](#clipboard), both rows appear. Filtering runs again after changes. The Windows grid processes the full data set with no built-in paging, so measure large inputs on the UI thread.

### Show an address as a single column {#groups}

In this separate [address example]({{github}}/website/ui/Desktop/Addresses.cs), the user may read the site in the detail but may only copy the city. Import `Immutive.StructuralView.Editing` for the access policy.

{{code:desktopAddress}}

{{code:desktopSummary}}

{{code:wpfGroup}}

The cell shows **Tokyo**. The summary callback receives `null` for HQ because copying is blocked. Use the supplied `text` function to respect that rule. Omitting the group column for this model raises `NotSupportedException`.

Select the cell and press Enter, click it, or call [`wpf.OpenCurrentGroup()`](../api/wpf-structuregrid/#member-opencurrentgroup). The grid owns the returned editor and opens it in another window. A regular cell returns `null`. The detail counts changes since opening. Closing it leaves edits in the shared draft.

A nested repeat opens a child grid **inside its parent cell**. Choose the outer repeat at creation so the parent row is known. Enter opens the child, and Esc after editing returns to the parent. Each grid has its own selection.

## Copy, paste and extend the menu {#clipboard}

Finish the cell edit and select the first Quantity cell. [`grid.CopySelection()`](../api/wpf-structuregrid/#member-copyselection) returns `"9"` for the screenshot, or `null` for a disjoint or restricted selection. [`grid.PasteSelection("6\r\n4")`](../api/wpf-structuregrid/#member-pasteselection) writes two rows once from the top left and returns `Applied`. A key, a summary column, an out-of-bounds rectangle or a failed validation rejects the entire paste. Inspect [`PasteResult`](../api/editing-pasteresult/) before reporting success.

Ctrl+C and Ctrl+V use the system clipboard. Right-clicking outside the selection starts a new one. Extend the WPF `ContextMenu` alongside Copy, Paste and SelectAll to reset the whole draft.

{{code:wpfMenu}}

## Keep the session alive for the right window {#lifetime}

Create, change and dispose the views on their UI thread. Use `Dispatcher.InvokeAsync` for updates from background work. In a modeless window, release your event handlers and call [`editor.Dispose()`](../api/wpf-structureeditor/#member-dispose) and [`grid.Dispose()`](../api/wpf-structuregrid/#member-dispose) on `Closed`. A `using` scope ending immediately after `Show()` would detach the controls too early.

The sample only edits in memory. The host finishes input, authorizes the operation and [saves the candidate through Editing](../editing/#commit). [Compare UI packages](../ui/) or see [both desktop views in one window]({{github}}/examples/DesktopPlayground/Program.cs).
