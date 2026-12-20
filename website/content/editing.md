# Validate and edit

A **draft** holds your changes while the original data stays intact. **Validation** checks whether a value follows the rules on your model. You can also validate an existing value without opening a draft.

## Change one coordinate in a draft {#point}

Start from [the original list](../concepts/#inputs), `before`. To enable editing, reference [`Immutive.StructuralView.Editing`](../guide/#packages) and add `[GenerateStructureEdits]` above `[GenerateStructureSchema("data")]` on [`Data`](../concepts/#model).

{{code:basicEdit}}

`BeginEdit` opens an editing session. `ByKey("A")` finds point A and `Set(15)` changes its X coordinate in the draft. **`original` is 10 and `draft` is 15.** The points in `before` are still A (10, 1) and B (20, 2).

To inspect both values, [run the full sample](../guide/#app) and set a breakpoint at the end of `Basic.Edit` in `website/sample/Basic.cs`.

<!-- next -->
**Development build.** Validation and Editing are [being tested for v1.0](https://github.com/Immutive/StructuralView/issues/171). These examples require more than the released Core 0.4.0 package.
<!-- /next -->

## Select the second of two equal values {#values}

Change only the second 5 in `[5, 5]` to 6. These values have no IDs, so use a zero-based position.

{{code:listModel}}

{{code:listEdit}}

Unpack the [sample project]({{base}}sample.zip) and run `dotnet run --project website/sample -- --lists` from the extracted folder. The first four lines show the original, draft, Undo and Redo. The last two show the layers in the next example. Both examples are in `website/sample/Lists.cs`.

The original stays `[5, 5]`. The draft contains `[5, 6]`. Call `edit.Undo()` to restore the pair and `edit.Redo()` to apply the change again.

`ByIndex(1)` looks up the second item in the draft’s current storage order. An existing binding follows its item when you move it within that draft. Obtain a fresh binding after removal or a successful save. To follow an item across snapshots, give it a stable key as you did for point A.

For example, swapping the two items in `[5, 5]` with `Move(1, 0)` records a move you can undo. Comparing those snapshots by value at each position gives zero differences.

A list rule runs on the rebuilt candidate. The editor can show the message for a fully visible, copyable list. A hidden or unavailable item can cause a generic notice instead. When hosting a grid alone, provide a summary for `session.Problems` and apply the same visibility checks.

## Distinguish two points named A {#nested}

The front and back layers each contain a point named A. Represent a point with a `Marker` containing its ID and X coordinate.

{{code:layers}}

{{code:nestedEdit}}

Only the back layer’s X changes from 20 to 25. The front layer retains 10. Both keys identify the point even after you reorder the layers. See `website/sample/Lists.cs` in the [runnable project]({{base}}sample.zip) for the check after moving a layer.

## Optional exercise with a validation rule {#validate}

In the [payment service](../examples/#service), `MaxAttempts` limits the number of attempts per payment. The model declares `[Range(1, 5)]` on this field. Use the Validation package to check an imported value of **0**.

{{code:validate}}

`validation.IsValid` is false. The single issue in `validation.Issues` describes the range violation. Pass the desired culture to its `GetMessage` method for a translated message. The sample uses the resource key `Retry_MaxAttempts_Range`.

### Correct the limit in a draft {#draft}

[Proposal A](../examples/#compare) extends the timeout and raises the limit from 2 attempts to 3. Keep the longer timeout and restore the limit to 2 in [the settings editor](../playground/?tab=edit).

As with `Data`, add `[GenerateStructureEdits]` to `Service`. Use the full schema and pass A as `proposal`. The session keeps a history of 20 operations.

{{code:begin}}

The app passes the integer from the input as `attempts` and finds the payment route by ID.

{{code:edit}}

Enter **0**. It is an integer, so `TryBuild` can construct this record. It falls outside the allowed range, so `valid` is false. **Undo** restores 3 and **Redo** reapplies 0. For text inputs, check `HasInvalidInput` for conversion errors too.

### Reject a save, then retry {#save}

The app supplies a save function. Here `calls` starts at 0 and `reject` is true only when simulating a rejection. Returning null declines the draft. On success the returned value becomes the new `edit.Original`.

{{code:save}}

| Action | Draft | Saved | Calls so far |
|---|---:|---:|---:|
| Try to save 0 | 0 | 3 | 0 |
| Enter 2 and choose **Reject save** | 2 | 3 | 1 |
| Choose **Save as B** | 2 | 2 | 2 |

The invalid value never reaches the save function. A rejected save keeps the draft. A successful save clears the pending change and stores revision B in memory.

[Compare A to B](../playground/?pair=a-b) to see the correction. [Compare production r42 to B](../playground/?pair=live-b) to see the remaining timeout change. Production stays at r42. The URL keeps the limit saved in B. **Reset** restores the original inputs. Leaving the page discards unsaved edits and undo history.

## Connect an application {#integrate}

Use one session for related screens. Read pending changes and problems from that session, identify rows by stable keys and group related changes with `Batch`. When a rule issues a warning, show it and use `CommitConfirmedAsync` only after confirmation. Errors still block the save.

In a real callback, verify permissions, rerun server-side checks, detect revision conflicts and return the snapshot the store accepted. A false return from [`CommitAsync`](../api/editing-editsession-2/#member-commitasync) alone cannot identify the cause. Check pending changes, input errors, validation and external updates before reporting a storage failure.

<!-- blazor -->
**Blazor.** Reference the Blazor package in the UI project. Pass an existing session to [`StructureEditor`](../api/blazor-structureeditor-2/) or supply `Schema`, `Value` and `OnCommit` for the component to manage the session. Set the layout’s `Tabs` to `false` to open child tables inside their parent cells. Tabs are on by default.

For a multilingual WebAssembly app, load the satellite assemblies for the languages you offer. Switching `Language` does not download missing translations. The [Blazor Web App example]({{github}}/eng/BlazorModes/Host/App.razor) starts with `applicationCulture: "ja-JP"` and uses English base resources. Test both the first and subsequent visits in Auto mode.
<!-- /blazor -->

<!-- winforms -->
**WinForms.** In a Windows project, use [`StructureEditor.Create(session)`](../api/winforms-structureeditor/). Update on the UI thread and dispose the control when finished. For a grid, pass the parent list to `StructureGrid.Create(session, Drawing.StructureFields.Layers.Source)` and open the child table in its parent row.
<!-- /winforms -->

<!-- wpf -->
**WPF.** In a Windows project, use [`StructureEditor.Create(session)`](../api/wpf-structureeditor/). Update on the UI thread and dispose the control when finished. As in WinForms, select the parent list for the grid to open a child table within a row.
<!-- /wpf -->

[Download the code]({{base}}sample.zip) · [Editing API](../api/editing-editsession-2/) · [Tests for rejection and retry]({{github}}/tests/EditingContracts/DeclaredValidation.cs)
