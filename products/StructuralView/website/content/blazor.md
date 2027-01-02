# Blazor · Generate a form and editable tables

`Immutive.StructuralView.Blazor` builds fields, groups and tables from [one draft](#start). Change a value in one layout and see it in [a second view](#layout). With your own controls, you can [use Editing directly](../editing/#integrate).

## See an invalid quantity block saving {#screen}

In an interactive Razor component, pass the [shipment session and save callback](#model) to `StructureEditor`. The app supplies the language switch.

{{code:blazorEditor}}

On **Parcels**, change the quantity for parcel **7** from **2** to **0** and press Tab. The editor highlights the cell, links the error to it and disables **Save**. The original quantity stays **2**.

![Blazor editor with two parcels. Row 7 has a changed quantity of 0, a range error and a disabled Save button.]({{base}}assets/blazor.png)

Unzip [this version’s source]({{repozip}}). Use the SDK in `global.json` and the .NET 10 runtime. Start the host from the repository root in development mode to serve local assets.

```sh
dotnet run --project eng/BlazorModes/Host -c Release -- --environment Development --urls http://127.0.0.1:5180
```

Open `http://127.0.0.1:5180/server` and select **Parcels**. The same app also serves `/wasm` and `/auto`.

## Share a session or let the component manage it {#start}

| Use case | What to pass to [`StructureEditor`](../api/blazor-structureeditor-2/) |
|---|---|
| Two views, history or app commands | `Session="@edit"`. Create the session once with `BeginEdit` and keep it across renders. Both views must receive the same instance. |
| One independent form | `Schema="@Shipment.StructureSchema.Editor()"` and `Value="@original"`. The component opens its own draft from a stable snapshot. |

Each editor subscribes to `Changed` and unsubscribes on [`Dispose`](../api/blazor-structureeditor-2/#member-dispose). Supply `OnCommit` on each view that may save. Omitting both sources of a draft throws `InvalidOperationException`.

## Connect the model and Razor projects {#model}

- **Model** — Use `Immutive.StructuralView.Editing` and the Core generator on the immutable root. [Shipment.cs]({{github}}/examples/EditingDomain/Shipment.cs) includes the delivery window and resource type. The key identifies each parcel, the range constrains quantity and the total is read-only.
- **UI** — Reference `Immutive.StructuralView.Blazor` [at the same version](../guide/#packages). It targets `net10.0`. Input and JavaScript interop need interactive rendering.

{{code:blazorModel}}

In [Editor.razor]({{github}}/eng/BlazorModes/Client/Editor.razor), import `EditingDomain`, `Immutive.StructuralView.Blazor` and `System.Globalization`. Put these members inside `@code` for the [first editor](#screen).

{{code:blazorSession}}

The [host page]({{github}}/eng/BlazorModes/Host/App.razor) loads `@Assets["_content/Immutive.StructuralView.Blazor/editor.css"]`. The sample’s `Accept` keeps changes in memory.

## Correct an error and save {#save}

| In the first table | Result |
|---|---|
| Enter **0** and press Tab | The 1–999 rule fails. Select the message to focus the field. Unparseable text also blocks saving and stays available for correction. |
| Enter **4** and press Tab | Total becomes **20**. **Original** shows **2**. **Review** lists one change. |
| Use the app’s **Undo**, then **Redo** | The error returns, then clears. The app enables history with `edit.EnableHistory(8)`. |
| Choose **Save** | The accepted quantity becomes **4**. Pending changes and history clear. |

**Reset all** discards draft edits. The restore arrow reverts one field. Warnings change the save action to **Accept warnings and save**. Errors, unresolved external updates and pending asynchronous checks block saving.

The [`CommitEdit<T>`](../api/blazor-commitedit-1/) callback receives a candidate and cancellation token. Recheck authorization, revision and rules on the server. Return the accepted snapshot, or `null` to keep the draft for retry.

The editor reports a failed save for `ArgumentException`, cancellation or errors recognized by `ExpectedError`, such as `ExpectedError="@(e => e is System.Net.Http.HttpRequestException)"`. Other exceptions propagate.

## Show the same draft in two layouts {#layout}

Enable **Customize**. The app adds this editor with [the same session](#start). Only the first editor has a save callback.

{{code:blazorSecond}}

![Second view before editing, with a read-only fee, the note Box, two-column delivery window and parcel 8 first in a paged table.]({{base}}assets/blazor-form.png)

Choose **General** in the first editor. Change the second editor’s note from **Box** to **Bag** and press Tab. Both show **Bag**. **Reset all** in either resets both.

The [`EditorLayout<T>`](../api/blazor-editorlayout-1/) combines a [row view](#grid) and a [note template](#input). Import `Immutive.StructuralView.Editing` for `EditMode`.

<details><summary>Show Customize() for this layout</summary>
{{code:blazorLayout}}
</details>

| Goal | Setting |
|---|---|
| Arrange fields | Set `Columns` to 1–8. Use `Flatten` to remove group divisions. [`FieldStyle`](../api/blazor-fieldstyle/) sets `Tab`, `Group`, `Order` (lowest first), `Label`, `Hint` and `Placeholder`. |
| Flag changes | Supply a CSS class in `ChangedClass` and a symbol in `ChangedMark`. Filter by **Changes and errors only**. |
| Limit actions | `Access` sets [edit and copy permissions](../ui/#access). Children inherit restrictions. Losing edit access after a change can block saving in that view. |
| Check one view | Use `Error` for local messages. Put shared rules in [Validation](../validation/). |

## Match the host’s theme {#theme}

In the [two-view example](#layout), add this rule to the host stylesheet after [loading editor.css](#model). The second view gets a green primary action and pale inputs. The first keeps the defaults. Switch the host class or variables to change the theme while keeping the same session.

```css
section[aria-label="Second view"] {
    --sv-accent: #00634f;
    --sv-input-background: #d5f4ec;
    --sv-font: 17px monospace;
}
```

Place these custom properties on a parent or on `.sv-editor`. The nearest value wins. Missing values use [the stylesheet defaults]({{github}}/src/StructuralView.Blazor/wwwroot/editor.css). Choose foreground and background together.

| Where | Properties |
|---|---|
| Surface and controls | `--sv-background`, `--sv-color`, `--sv-font` (CSS font shorthand), `--sv-border` (color). Set `--sv-input-background`, `--sv-input-color` for controls and focused table inputs. |
| Density | `--sv-input-height` sets the minimum height. Set `--sv-gap` (one length), `--sv-padding` and `--sv-radius` for spacing and corners. |
| Primary action and pressed tabs | `--sv-accent`, `--sv-accent-color` |
| Table and review headers | `--sv-header-background`, `--sv-header-color` |
| Changes and selection | `--sv-change-background`, `--sv-change-color`, `--sv-change-marker`, `--sv-selection-background`, `--sv-selection-color` |
| Feedback | `--sv-error-color`, `--sv-warning-color`, `--sv-focus` |

**Changed** fields and summary buttons carry `[data-sv-changed]`. Replacing `ChangedClass` replaces the default `.sv-changed` fill. On a selected cell (`td[data-sv-selected]`), the selection background takes priority and a line marks the change. A focused input uses its own surface and focus ring. A double line marks the start edge of an invalid control, even with an empty field or forced colors. Keep the text, `[aria-invalid=true]`, `.sv-warning`, `readonly` and `disabled` states visible, including in forced colors. Check contrast and focus in your own templates and third-party themes.

In the [Playground form]({{github}}/site/Playground/GeneratedEditorDemo.razor), set the fee to **0** to see a warning. Switch **Theme** between **Default**, **Dark** and **Compact** before reviewing the change. The stylesheet leaves the draft, validation and save permissions intact.

## Customize one input {#input}

Booleans get checkboxes, regular enums a list, supported flags multiple checkboxes and `DateOnly` a date input. Fields without a parser are read-only.

- **Change conversion for a column** — Set `EditorLayout.Conversions` to the [shared unit conversions](../editing/#units). In the host above, choose **Edit seconds** and enter 2.25. Review and storage show 2250 ms.
- **Add text beside the standard control** — Use `Hint` for fixed text and [`Supplement`](../api/blazor-fieldstyle/#member-supplement) for text derived from the current typed draft value in storage units. With the standard control, assistive technology can read that text alongside any error. The editor calls `Supplement` only while the field allows editing and copying and the input has converted successfully. Return `null` for an unknown value to omit the text.
- **Choose a keyboard for a text input** — Use [`InputMode`](../api/blazor-fieldstyle/#member-inputmode) for the browser’s keyboard hint. For example, the configuration editor uses `new FieldStyle(Hint: "/ 64") { InputMode = "numeric" }`. The text field still uses the editor’s conversion and can retain a failed entry for correction. The orders example uses the same keyboard hint with `Supplement = value => value is int id ? catalog.Get(id)?.Name : null`, where `catalog` is the app’s product lookup.
- **Change the markup** — Use `FieldStyle.Template`. The note template receives [`EditorInput`](../api/blazor-editorinput/) when editable.

{{code:blazorNote}}

Keep the ID, label, error association and element reference for navigation from an error. `Text` includes unconverted input. `Input` checks access and reports conversion success. Validation can still fail. Templates have no direct setter for the draft.

## Filter, navigate and copy rows {#grid}

The second editor’s [`RowView`](../api/editing-editsession-2/#member-rowview) keeps prices of at least 5, sorts highest first and groups by quantity. Parcel 8 appears first at 9. Change parcel 7’s price to 4 in the first editor. It disappears from the second table but stays in **Review**.

Keep the same [RowView](../editing/#grid) across renders. Click a column name to cycle through ascending, descending and unsorted. Shift-click a second column to add a priority. Use the column menu to filter or group. Set `Flatten` to omit parent headings or override a heading with `FieldStyle.Group`. Set `AllowColumnLayout = false` to prevent users moving, resizing or hiding input columns. Hiding a column leaves permissions unchanged.

| Task | Behavior |
|---|---|
| Search by city or site | In the [orders example]({{github}}/site/Playground/GeneratedEditorDemo.razor), type `tok` to find order 7 or `WEST` for order 8. [Search](../editing/#search-columns) reads the current draft. Blocking site copying hides the box and clears the search. |
| Page through rows | `PageSize = 1` shows one per page, zero shows all. Storage order stays intact. Header filters apply across pages. |
| Restrict visibility | Use `ShowRow`. **Include filtered-out rows** clears ordinary filters. Use only permitted values in headings. Keyless identities last one draft. |
| Summarize a group | Pass a session [`GroupColumn`](../api/editing-editsession-2/#member-groupcolumn) to `GroupColumns`. Details open from the summary and cannot contain another group column or table. |
| Open a child table | Tabs are the default. With `Tabs = false`, press Enter on the cell button, Tab through the child and Esc to close. Each child has independent paging and selection. |

If a row key is excluded, hidden or unavailable for copying, the editor uses a storage position such as **#1** in headings, child table names, errors and change reports. After removal this is the original position. Keyless lists use zero-based indices. The underlying key still identifies the row. Apply authorization before sending data to the browser. The host must also restrict its own summaries, buttons and query labels. Try **Hide order IDs** in the [orders example]({{github}}/site/Playground/GeneratedEditorDemo.razor).

**Review** shows added, removed and moved rows in the same Before and After columns as field edits. For example, remove order 7 from the first position. Its row is marked **Removed**, with **Row 1** under Before and **No row** under After. Positions follow the stored order even when the view is sorted. The change count includes field edits and row operations. The draft HTML report uses the same columns.

Drag an input heading within its group or use the move buttons in its menu. Set a width of 96–1,024 pixels, hide the column or pin one top-level input column. The editor keeps layout choices locally. **Reset table view** restores the initial layout and base query. A hidden column may still filter the result. Restore it from the action bar to edit its condition.

Use **Choose a value** in a column menu to replace its condition with one equality filter. Counts include rows on every page that match the app query and the other columns’ filters, before collapsing groups. For example, filter price with `>=9901`, then open **Choose a value** on quantity to see `1 (100)`. If any permitted row blocks copying that column, the editor withholds both the choices and the counts. If the app query returns no rows, the editor retains the filter and hides its text until it can recheck access.

In [the order grid]({{github}}/site/Playground/GeneratedEditorDemo.razor), open **Access, filters and row actions**, choose **Show address columns** and **Add order 9**. To keep both East and West, open **Choose a value** on the site column, turn on **Select multiple values**, search for `st` and choose **Select all shown**. Changing the search keeps the checks. **Uncheck all** also removes checks outside the search. Only **Apply selection** changes the rows. You can select up to 100 distinct values. To remove the active condition, use **Clear filter**.

To [restore the order grid]({{github}}/docs/grid-layout.md), save the JSON returned by `SaveGridLayout` after rendering and pass it to `RestoreGridLayout`. Filter values may contain personal data. Keep settings separate for each user and grid and check the returned list of skipped settings.

Choices use the same comparisons as typed conditions. The labels `null`, `""` and `"null"` mean a missing value, an empty string and the literal string null. Use **Search choices** to match part of a label, ignoring case and excluding its count. With 10,000 prices, type `0000` to find `10000 (1)`. The rows and totals stay unchanged until you select the price. The count shows how many rows the choice will select. If the prices are `10` and `10.00`, searching for `.00` offers `10.00 (2)` because both prices have the same value. Close the list to clear the search. If more than 100 distinct values still match, narrow the search.

The editor applies that limit before it checks which values can be selected. If a distance column contains a missing value, two readings of 10, NaN and infinity, the menu offers `null (1)` and `10 (2)` and indicates that it omitted some values. NaN and infinity cannot be used in an equality filter. If no selectable values match your search, clear or change the search text.

For large tables, try [paging through 10,000 parcels]({{github}}/site/Playground/GeneratedEditorDemo.razor). Enable header operations, sort by price and filter with `>=9901` to see 100 parcels over two pages. For fixed-height rows, [the virtual catalog]({{github}}/site/Playground/VirtualCatalog.razor) uses Blazor’s `Virtualize` with an ordered snapshot of IDs. Edit a quantity, reverse the order with **ID** and choose **Return to cell**. The [application]({{github}}/examples/EditingDomain/CatalogEditor.cs) keeps focus and selection by ID. `StructureEditor` itself uses paging.

### Try a two-cell paste {#paste}

In the initial table, focus the first price and press Shift + Right, then Ctrl+C. A spreadsheet receives **5** and **2** in adjacent cells. Copy the edited pair and press Ctrl+V at the first price.

| Price and quantity | Result for parcel 7 |
|---|---|
| **7** and **0** | The invalid quantity rejects both changes. Price stays **5** and quantity stays **2**. |
| **7** and **3** | Both enter the draft. **Review** shows two changes. Download `draft-changes.html` to inspect them. |

Use HTTPS or localhost and allow clipboard access. Drag or use Shift + arrows to select a rectangle on the current page. Copy uses tabs. Paste starts at the top left. **Copy or paste a range** accepts coordinates. Select again after changing pages or views. Stale, restricted or invalid targets can reject the entire paste.

The HTML report covers pending changes. Invalid input, locked edits or copy restrictions can block export. Check save status separately.

## Manage rendering, language and cleanup {#lifecycle}

- **Updates** — Serialize writes. For a custom summary, subscribe to `Changed`, call `InvokeAsync(StateHasChanged)` and unsubscribe on disposal. The editor releases its own subscriptions and grid interop.
- **Navigation** — In component-owned mode, a new `Value` during editing prompts a reset before reload. `WarnOnLeave` defaults to true. The second view suppresses the duplicate prompt. Recovering a draft after disconnection requires app support.
- **Translation** — `Language` selects messages, `Culture` controls conversion and `Labels` resolves keys like `EditorLabels.Save`. Use `EditorLayout.Translate` for captions. To flag warnings, set `ProblemText` to `p => p.Warning ? "⚠ " + p.GetMessage(Language) : p.GetMessage(Language)`.

WebAssembly needs satellite assemblies at startup. The sample loads Japanese and uses English base resources. Parcel fields have translations. **Parcels** retains the model spelling. The [browser test]({{github}}/eng/verify_blazor.py) covers .NET 10 and 11 on Server, WebAssembly and Auto, including a repeat visit after WebAssembly loads.
