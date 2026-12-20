# Blazor · Generate a form and editable tables

`Immutive.StructuralView.Blazor` turns one [Editing session](../editing/) into a form with fields for individual values, sections for groups and tables for lists. You can replace one control, change the table order or open a second view without making a second copy of the draft.

## See a validation error in the table {#screen}

Here a user changed the quantity of parcel **7** from **2** to **0**. The editor highlights that cell, links the error to it and disables **Save**. The original still holds **2**.

![Blazor editor with two parcels. Row 7 has a changed quantity of 0, a range error and a disabled Save button.]({{base}}assets/blazor.png)

Unzip [the source for this version]({{repozip}}). Use the SDK in [global.json]({{github}}/global.json) and the .NET 10 runtime. Run this command from the repository root. Development mode serves the static assets for the local build. Open `http://127.0.0.1:5180/server` and choose **Parcels**. The same app serves `/wasm` and `/auto`.

```sh
dotnet run --project eng/BlazorModes/Host -c Release -- --environment Development --urls http://127.0.0.1:5180
```

## Connect a model to a Razor component {#start}

Reference [`Immutive.StructuralView.Editing`](../editing/) in the model project and [`Immutive.StructuralView.Blazor`](../guide/#packages) in the UI. The UI package targets `net10.0`. Use [`StructureEditor`](../api/blazor-structureeditor-2/) in an interactive render mode for input and JavaScript interop. With an existing hand-built form, you can bind to Editing directly.

**Model.** Enable schema and editing code generation on the immutable root. The complete [Shipment.cs]({{github}}/examples/EditingDomain/Shipment.cs) includes the delivery window and the resource type. The key identifies a row, the range constrains its quantity and the calculated total is read-only.

{{code:blazorModel}}

**Component.** In [Editor.razor]({{github}}/eng/BlazorModes/Client/Editor.razor), import `EditingDomain`, `Immutive.StructuralView.Blazor` and `System.Globalization`. Put these members inside `@code`. Keep the session across renders.

{{code:blazorSession}}

Place the component in the Razor markup. The language switch belongs to the host. The [host page]({{github}}/eng/BlazorModes/Host/App.razor) loads the packaged stylesheet through `@Assets["_content/Immutive.StructuralView.Blazor/editor.css"]`.

{{code:blazorEditor}}

Use **`Session`** for shared state, history or app-driven commands. For one self-contained form, supply **`Schema`** from `Shipment.StructureSchema.Editor()` and **`Value`** from a stable snapshot instead. The component then creates its own session. Omitting both sources throws `InvalidOperationException`. Supply **`OnCommit`** to enable saving in either case.

## Correct an error and accept a snapshot {#save}

| Action in the first table | What to check |
|---|---|
| Enter **0** in the first quantity and press Tab | The 1–999 rule fails. Choose the message to focus the field. Invalid numeric text also blocks saving and stays available for correction. |
| Enter **4** and press Tab | Total becomes **20**. **Original** shows **2**. **Review** lists one change. |
| Use the host's **Undo**, then **Redo** | The error returns, then clears. The host calls `edit.EnableHistory(8)` to keep these steps. |
| Choose **Save** | The accepted quantity becomes **4**. The pending change and history clear. The sample stores data in memory. |

The [`CommitEdit<T>`](../api/blazor-commitedit-1/) callback receives a candidate and cancellation token. Check authorization, the stored revision and the rules again at the server. Return the snapshot actually accepted, or `null` to keep the draft for retry. Warnings change the action to **Accept warnings and save**. Errors, unresolved external updates and outstanding asynchronous checks block saving.

The editor reports a failed save for `ArgumentException`, cancellation or an exception recognized by `ExpectedError`. For a remote save, `ExpectedError="@(e => e is System.Net.Http.HttpRequestException)"` handles a request failure. Other exceptions propagate. **Reset all** discards the draft edits. The restore arrow reverts one field.

## Show the same draft in two layouts {#layout}

Choose **Customize** in the host. This adds a second editor. In the first, choose **General**. Change the second editor's note from **Box** to **Bag** and press Tab. Both notes now read **Bag**. Only the first editor has a save callback. **Reset all** in either editor resets both.

![Second view with a read-only fee, custom note box, two-column delivery window and parcel 8 first in a paged table.]({{base}}assets/blazor-form.png)

{{code:blazorSecond}}

Import `Immutive.StructuralView.Editing` for `EditMode`. This [`EditorLayout<T>`](../api/blazor-editorlayout-1/) combines a [row view](#grid) with a [note template](#input).

{{code:blazorLayout}}

| Goal | Setting and effect |
|---|---|
| Arrange the form | `Columns` uses 1–8 columns. `Flatten` removes the default group divisions. [`FieldStyle`](../api/blazor-fieldstyle/) sets a field's `Tab`, `Group`, `Order`, `Label`, `Hint` and `Placeholder`. Lower orders come first. |
| Flag changes | Set `ChangedClass` to a CSS class you provide and `ChangedMark` to a visible symbol. **Changes and errors only** narrows the display. |
| Limit actions | `Access` returns [`EditAccess`](../api/editing-editaccess/). `ReadOnly` permits focus, `Disabled` prevents it and `Hidden` omits the field. Set `AllowCopy` separately. A child inherits parent restrictions. A changed field that loses edit access can block saving in that view. |
| Add a local check | `Error` supplies a message for the current view. Put a rule that must hold in every view in [Validation](../validation/). |

## Replace one input {#input}

The editor chooses a checkbox for a Boolean value, a list for a regular enum, checkboxes for supported flags and a date input for `DateOnly`. A field without a parser is read-only. Use [`Convert`](../api/blazor-editorlayout-1/#member-convert) with a representative field and a culture-aware formatter and parser to change text conversion across a column.

For different markup, use `FieldStyle.Template`. The note template receives [`EditorInput`](../api/blazor-editorinput/) when the field is editable.

{{code:blazorNote}}

Keep the ID, label, error association and element reference so that users can follow an error to the control. `Text` includes unconverted input. `Input` checks access and returns whether conversion succeeded. A successful conversion can still violate a rule. The template has no direct setter for the draft.

## Filter, navigate and copy rows {#grid}

- **Sort and group.** The [`RowView`](../api/editing-editsession-2/#member-rowview) above keeps prices of at least 5, sorts highest first and groups by quantity. Parcel 8 appears first at 9. Change parcel 7's price to 4 in the first editor. Its row disappears from the second table but the change stays in **Review**. `PageSize = 1` shows one row per page. Zero shows all rows. Filtering and sorting preserve storage order. Supply your own query controls or context menu.
- **Restrict visibility.** Use `ShowRow` for a row visibility policy. For a keyless list its identity is local to the draft. A filter can be cleared by **Include filtered-out rows**. Never rely on filtering for authorization. Use only permitted values in group headings.
- **Open details.** For a group within a row, pass a session [`GroupColumn`](../api/editing-editsession-2/#member-groupcolumn) to `GroupColumns` to show a summary and open its fields. Details cannot contain another group column or table. For a repeated child, tabs are the default. With `Tabs = false`, press Enter on its cell button, Tab through the child controls and Escape to close. Child tables keep their own pages and selections.
- **Transfer a rectangle.** Drag or use Shift + arrow keys on the current page. Ctrl+C copies tab-separated values. Ctrl+V pastes from the top-left cell. You can also enter coordinates in **Copy or paste a range**. Use HTTPS or localhost and allow clipboard access. A stale, inaccessible or invalid target can reject the entire paste. Select again after a page or view change.
- **Export a draft.** Open **Review** to download HTML before saving. Invalid input, locked edits or a change that cannot be copied can disable export. This report describes a draft and cannot establish that a save succeeded.

### Try a two-cell paste {#paste}

Start with the original table. Focus the first price, press Shift + Right, then Ctrl+C. A spreadsheet receives **5** and **2** in adjacent cells. Edit the two cells there, copy them and paste at the first price in Blazor.

| Price and quantity | Result for parcel 7 |
|---|---|
| **7** and **0** | The invalid quantity rejects both values. Price stays **5** and quantity stays **2**. |
| **7** and **3** | Both values enter the draft. **Review** shows two changes. You can download `draft-changes.html`. |

## Manage rendering, language and cleanup {#lifecycle}

**Own the session where the draft should live.** The component subscribes to `Changed` and Blazor calls [`Dispose`](../api/blazor-structureeditor-2/#member-dispose) to detach and release grid interop. For a separate summary, subscribe in the host, use `InvokeAsync(StateHasChanged)` and unsubscribe on disposal. Serialize writes. In component-owned mode, a new `Value` reference during editing prompts a reset before reload. `WarnOnLeave` defaults to true. The second view disables its duplicate prompt. A prompt cannot recover a draft after a lost circuit.

**Choose language separately from number formats.** `Language` selects messages, `Culture` controls conversion and `Labels` can resolve keys such as `EditorLabels.Save`. Use `ProblemText` to customize issues, for example `p => p.Warning ? "⚠ " + p.GetMessage(Language) : p.GetMessage(Language)`. Use `EditorLayout.Translate` for view-specific captions. The sample has Japanese resources for parcel fields. The table name **Parcels** retains the model spelling.

WebAssembly needs the corresponding satellite assemblies at startup. The host requests Japanese and uses English base resources. The [browser test]({{github}}/eng/verify_blazor.py) checks .NET 10 and 11 in Server, WebAssembly and Auto, including a repeat visit after WebAssembly loads.

[Compare UI packages](../ui/) · [Run the complete Blazor app]({{tree}}/eng/BlazorModes) · [Build a custom UI with Editing](../editing/)
