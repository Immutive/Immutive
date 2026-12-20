# Choose a UI

Connect a form and grid to the same editing session. A correction in the form appears in the grid. Both show the same original values, validation results and undo history without a separate synchronization layer.

## See actual screens and code {#screens}

<!-- blazor -->
- [Blazor](../blazor/) brings forms and tables to an interactive web app. Try field templates, paging, reviewing changes and saving.
<!-- /blazor -->
<!-- wpf -->
- [WPF](../wpf/#screen) places a form and a `DataGrid` in one window. Follow a quantity change and an invalid value in both views.
<!-- /wpf -->
<!-- winforms -->
- [WinForms](../winforms/#screen) integrates an editor and a `DataGridView` into an existing form. Try range paste and a menu command.
<!-- /winforms -->
- [Custom controls](../editing/#integrate) need only Editing. When your inputs and navigation are already defined, handle text conversion, notifications, navigation to errors and unsubscription in your app.

For read-only tables or trees, start with [Core projection](../display/#tables).

## Decide what to share {#shared}

Open one session for each shared draft. To edit independently, open separate sessions. The [application handles conflicts](../editing/#external) and database writes.

- **Input**. Check both [unparsed input](../editing/#input) and validation results. A partial number and a parsed number outside the allowed range need different feedback.
- **Rows**. Sorting, filtering and grouping rows affect presentation. Hidden rows can still have errors. Showing a structural group in a summary column with details is a separate operation.
- **Access**. Filtering cannot enforce authorization. Apply view, edit and copy restrictions to [all views](../editing/#permissions) and enforce permissions again on the server.
- **Save**. Finish input in both views and review the draft before [committing](../editing/#commit). If saving fails, keep displaying the same draft.

## Platform differences {#platforms}

| Platform | Controls and rows | Interaction and cleanup |
|---|---|---|
<!-- blazor -->
| [Blazor](../blazor/#layout) | Replace templates in Razor. Show child tables in tabs or cells. Paging is built in. | Browser clipboard permissions apply. Supply your own menu. Disposal follows component lifetime. |
<!-- /blazor -->
<!-- wpf -->
| [WPF](../wpf/#views) | Place native controls, query rows with `CreateView` and bind custom controls to the draft. | `ContextMenu` and the OS clipboard. Call `Dispose` on the UI thread when the window closes. |
<!-- /wpf -->
<!-- winforms -->
| [WinForms](../winforms/#views) | Add controls to a container. Use `CreateWithGroups` for summary columns and `CreateView` for row queries. | `ContextMenuStrip` and the OS clipboard. The parent form can dispose its children, or call `Dispose` explicitly. |
<!-- /winforms -->

[Dependencies by project](../overview/#projects) · [Install matching versions](../guide/#packages)
