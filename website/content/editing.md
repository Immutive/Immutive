# Validate and edit

A **draft** holds your changes while the original data stays intact. **Validation** checks whether a value follows the rules on your model. You can also validate an existing value without opening a draft.

## Change one coordinate in a draft {#point}

Start from [the original list](../concepts/#inputs), `before`. To enable editing, reference [`Immutive.StructuralView.Editing`](../guide/#packages) and add `[GenerateStructureEdits]` above `[GenerateStructureSchema("data")]` on [`Data`](../concepts/#model).

{{code:basicEdit}}

`BeginEdit` opens an editing session. `ByKey("A")` finds point A and `Set(15)` changes its X coordinate in the draft. **`original` is 10 and `draft` is 15.** The points in `before` are still A (10, 1) and B (20, 2).

To inspect both values, [run the full sample](../guide/#app) and set a breakpoint at the end of `Basic.Edit` in `website/sample/Basic.cs`.

<!-- next -->
**Development build.** Validation and Editing are under review for stabilization. Check [the current scope](https://github.com/Immutive/StructuralView/issues/171) before planning a release around them.
<!-- /next -->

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
**Blazor.** Reference the Blazor package in the UI project. Pass an existing session to [`StructureEditor`](../api/blazor-structureeditor-2/) or supply `Schema`, `Value` and `OnCommit` for the component to manage the session.
<!-- /blazor -->

<!-- winforms -->
**WinForms.** In a Windows project, use [`StructureEditor.Create(session)`](../api/winforms-structureeditor/). Update on the UI thread and dispose the control when finished.
<!-- /winforms -->

<!-- wpf -->
**WPF.** In a Windows project, use [`StructureEditor.Create(session)`](../api/wpf-structureeditor/). Update on the UI thread and dispose the control when finished.
<!-- /wpf -->

[Download the code]({{base}}sample.zip) · [Editing API](../api/editing-editsession-2/) · [Tests for rejection and retry]({{github}}/tests/EditingContracts/DeclaredValidation.cs)
