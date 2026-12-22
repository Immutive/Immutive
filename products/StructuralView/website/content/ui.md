# Choose a UI

Use a **form** to edit a whole object or a **grid** to compare rows and paste ranges. Connect both to one Editing session and a correction in the form appears in the grid. The views share the draft, validation results and any enabled undo history.

## Choose by screen {#screens}

| What you need | Start here |
|---|---|
<!-- blazor -->
| An interactive web form with editable lists | [Blazor](../blazor/) · Reuse the draft in a second layout |
<!-- /blazor -->
<!-- wpf -->
| A WPF form and a DataGrid | [WPF](../wpf/) · Filter rows and show an address in one column |
<!-- /wpf -->
<!-- winforms -->
| An editor and a DataGridView in a Windows form | [WinForms](../winforms/) · Paste two quantities and reset the cart |
<!-- /winforms -->
| Your existing controls and navigation | [Editing](../editing/#integrate) · Handle input, notifications, errors and cleanup yourself |
| Read-only tables or trees | [Core](../display/#tables) · Project values without opening a draft |

[Add the UI reference](../guide/#packages) to the screen project. A [separate model project](../overview/#projects) can stay independent of the UI.

## Platform differences {#platforms}

| UI | Layout and rows | Clipboard and cleanup |
|---|---|---|
<!-- blazor -->
| [Blazor](../blazor/#layout) | Razor templates, paging, child grids in tabs or cells | Browser permission required. Supply your own menu. Blazor disposes the component. |
<!-- /blazor -->
<!-- wpf -->
| [WPF](../wpf/#views) | Native controls, child grids in cells, no built-in paging | OS clipboard and `ContextMenu`. Dispose both controls on the UI thread when the window closes. |
<!-- /wpf -->
<!-- winforms -->
| [WinForms](../winforms/#views) | Native controls, child grids in cells, no built-in paging | OS clipboard and `ContextMenuStrip`. Disposing the form releases child controls. Dispose removed controls yourself. |
<!-- /winforms -->

<!-- winforms -->
In the lower left orders grid of the [Windows Playground]({{github}}/examples/DesktopPlayground/Program.cs), sort **Price** in descending order. Paste 3 and 4 on separate lines into **Quantity** on the left. The right grid stays in storage order, with **4 for ID 7 and 3 for ID 8**. The total is 100. Paste 2 and 1 in the same display order to restore the total of 50. The [transfer check]({{github}}/examples/DesktopPlayground/OrderTransfer.cs) verifies the same targets after a column move and rejects both rows if the second is locked.
<!-- /winforms -->

## Decide what to share {#shared}

- **Draft** — Use separate sessions for independent edits. Before [committing](../editing/#commit), finish input in all connected views. Check [unparsed text](../editing/#input) as well as validation errors.
- **Rows** — Filtering, sorting or grouping rows preserves storage order. A filtered-out row can still block saving. A group column instead collects fields of one row into a cell that opens details.
- **Storage** — The application [resolves conflicts](../editing/#external) and writes to the database. Keep the draft on failure.

## Allow reading without copying {#access}

`ReadOnly` still allows focus and, by default, copying. Use `new EditAccess(EditMode.ReadOnly, AllowCopy: false)` to keep focus but block copying. Choose `Disabled` to prevent focus or `Hidden` to omit the field.

Apply the [access policy](../editing/#permissions) to every view and check authorization again on the server. Anyone who can clear a filter can see the rows it excluded.
