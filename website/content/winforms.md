# WinForms · Generate a form and a data grid

Add `Immutive.StructuralView.WinForms` to a Windows Forms app to generate a `UserControl` for the whole draft or a `DataGridView` for a collection. Both controls use [Editing](../editing/). When a user changes a value, the session updates every attached view. You can skip the mutable row copies and the event handlers that would otherwise synchronize the form and grid.

## Inspect the result in a DataGridView {#screen}

Change the two Quantity boxes in the form from **3 to 9** and **5 to 0**. The grid marks Pen as changed and places an error icon on Paper. The form shows the original quantities and the message `Enter 1 to 99.` beside the invalid entry.

![Native Windows Forms editor above a DataGridView. Pen shows 9, Paper shows 0 with a red error icon and both have Restore buttons.]({{base}}assets/winforms.png)

Click **Restore** beside Paper to return it to 5 in both controls while retaining Pen’s 9. The original cart stays at 3 and 5 throughout this exercise.

To try the [desktop project]({{tree}}/website/ui/Desktop) on Windows, extract [this version’s source]({{repozip}}) and run the following command from the repository root with the SDK specified in `global.json` and the .NET 10 Desktop Runtime.

```sh
dotnet run --project website/ui/Desktop -- --winforms
```

Pass the current range error from `session.Problems` to [`grid.TryReveal(issue)`](../api/winforms-structuregrid/#member-tryreveal) to select its cell or open a detail. For a filtered-out row try [`editor.TryReveal(issue)`](../api/winforms-structureeditor/#member-tryreveal) on the full form. Corrected, hidden or disabled targets can return `false`. Provide an access-checked summary for global or unreachable issues.

## Add generated controls to a Form {#start}

Enable `UseWindowsForms` in a `net10.0-windows` project and reference `Immutive.StructuralView.WinForms`. In a separate model library, reference Editing and use the generator from Core. The comparison project above also references WPF. You can omit it in a WinForms app. See [project setup](../guide/#packages).

{{code:desktopModel}}

[WinFormsDemo.cs]({{github}}/website/ui/Desktop/WinFormsDemo.cs) imports `Immutive.StructuralView.WinForms`. Pass the session to [`StructureEditor.Create`](../api/winforms-structureeditor/#member-create). For [`StructureGrid.Create`](../api/winforms-structuregrid/#member-create), also pass the repeat to display. The controls build their own fields and columns.

{{code:winformsBind}}

Call `Application.Run(window)` in the same `using` scope at the app’s entry point. To embed the pair in an existing form, add the controls to a panel’s `Controls` collection in the order shown. The grid docks to the bottom first, then the editor fills the remaining space.

## Adjust the form and locate errors {#layout}

The editor arranges groups and keyed rows vertically in a scrolling `FlowLayoutPanel`. A non-nullable `bool` such as Express gets a checkbox. Quantity gets a text box. Keys, computed fields and values with no supported parser are read-only. The grid uses text cells for scalar values.

| To change | Use |
|---|---|
| Input control | For a `NumericUpDown`, hide the generated field with `access` and [connect your own control](../editing/#permissions) to the draft. For example, call `session.Fields.Items.ByKey(1).Quantity.Set(6)` and listen to `session.Changed` for updates. The factory has no per-field control selector. |
| Access | Pass a function returning [`EditAccess`](../api/editing-editaccess/) to each view. `ReadOnly` keeps a field accessible, `Disabled` blocks interaction, `Hidden` omits it. Parent restrictions apply. Call `session.Refresh()` when the policy changes. |
| Formatting and text | Choose `culture` for conversion and `language` for UI messages. Use `labels` to override resources such as `EditorLabels.Paste`. The example’s range message is English. Use [validation resources](../validation/#messages) for other languages. |

Entering `x` preserves the text for correction and sets `session.HasInvalidInput`. Entering `0` succeeds as an integer and violates the range rule. Look in `session.Problems` for that issue. The editor sets `AccessibleDescription` on the input. The grid also exposes `ErrorText` and `ToolTipText` on the cell.

## Paste two quantities in one operation {#clipboard}

Finish editing the cell, select Pen’s Quantity and press Ctrl+C. [`grid.CopySelection()`](../api/winforms-structuregrid/#member-copyselection) also gives you the text `"9"` in code. It returns `null` for a disjoint selection or if any cell blocks copying.

Press Ctrl+V with two lines, 6 and 4, on the clipboard. You can test the same change without the clipboard using [`grid.PasteSelection("6\r\n4")`](../api/winforms-structuregrid/#member-pasteselection). The grid applies the source once from the top left. The form now shows 6 and 4, and the error disappears.

Check [`PasteResult`](../api/editing-pasteresult/) for `Applied`. A paste extending past the grid, touching a key or summary column, or failing conversion or validation leaves the entire draft as it was. Select the range again after a row move or column change.

Right-clicking outside a selection makes that cell the new starting point. Keep the default Copy, Paste and SelectAll actions and add a draft reset to the native `ContextMenuStrip`.

{{code:winformsMenu}}

## Choose the grid factory {#views}

| Factory | When to use it |
|---|---|
| [`Create`](../api/winforms-structuregrid/#member-create) | Follow draft order for a repeat with no direct group fields. |
| [`CreateView`](../api/winforms-structuregrid/#member-createview) | Show a subset, change the order or label groups of rows. Pass `[]` if there are no group columns. |
| [`CreateWithGroups`](../api/winforms-structuregrid/#member-createwithgroups) | Keep draft order and present each direct group as a button column. Pass the same column definitions to `CreateView` to combine both features. |

For a second grid, add `filtered` to another panel. This query sorts positive quantities in descending order, then groups them by the first occurrence of each label. It leaves storage order unchanged. The generated columns disable the default header sort.

{{code:winformsView}}

With 9 and 0 only Pen appears under Bulk. The hidden row’s error still affects the session. With 6 and 4 the view has both rows. The grid reevaluates rows on change and has no built-in paging. Test responsiveness with a realistic row count.

### Open a group or a child table {#groups}

In this separate [address example]({{github}}/website/ui/Desktop/Addresses.cs), a policy keeps the site readable but blocks copying. Import `Immutive.StructuralView.Editing` to define it.

{{code:desktopAddress}}

{{code:desktopSummary}}

{{code:winformsGroup}}

The button shows **Tokyo**. The supplied `text` function returns `null` for HQ because the site cannot be copied. Provide a column for each direct group or creation can throw `NotSupportedException`.

Click the button, press Enter, or call [`forms.OpenCurrentGroup()`](../api/winforms-structuregrid/#member-opencurrentgroup) on the selected group cell. The grid owns the editor in the separate form. Its title counts changes since opening. Closing it keeps the shared draft. On a regular cell the method returns `null`.

A nested collection opens a child grid inside its parent cell. Select the outer repeat at creation so a parent row can be identified. Click the cell or press Enter to open it. After finishing a cell edit press Esc to return. The child has an independent selection and inherits the parent’s restrictions.

## Manage the controls’ lifetime {#lifetime}

Change the session on the UI thread. Use `Control.InvokeAsync` to return from a worker. Disposing a WinForms form disposes its child controls and releases their subscriptions. If you remove and replace a control yourself, call `Dispose()` on the old control. Unsubscribe any handlers you added.

The sample keeps edits in memory. The host finishes active cell input, checks authorization and [saves the candidate](../editing/#commit). [Compare UI packages](../ui/) or see [both Windows controls in one application]({{github}}/examples/DesktopPlayground/Program.cs).
