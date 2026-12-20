# Correct a proposal without changing production

In [the editor](../playground/?tab=edit), start from [proposal A](../examples/#compare). Keep its new timeout and bring `MaxAttempts` back from 3 to 2. Save the revised proposal B in memory. Production remains at r42.

<!-- next -->
**Development build.** Validation and Editing are stabilization candidates. Check the [scope under review](https://github.com/Immutive/StructuralView/issues/171) before planning a release around them.
<!-- /next -->

## Validate an import {#validate}

For a model you have already constructed, the Validation package can check its declared rules without an editing session. This exercise creates one route with zero allowed attempts.

{{code:validate}}

The [service model](../examples/#service) declares `[Range(1, 5)]` on `MaxAttempts`. The result has `IsValid` set to false and one issue. Use `GetMessage` on that issue with the desired culture. The sample uses the resource key `Retry_MaxAttempts_Range`.

## Open a draft {#draft}

For interactive edits, use the Editing package and add `[GenerateStructureEdits]` to the schema root. Begin with the **full schema** and proposal A. Enable a history of 20 operations.

{{code:begin}}

The editor passes an integer from the input as `attempts`. It uses the same stable route key as the comparison.

{{code:edit}}

Enter **0**. The input parses as an integer but violates the declared range. `TryBuild` can still construct this record. Check validation separately. For text inputs, also check `HasInvalidInput` for conversion errors. Undo returns to 3 and Redo reapplies 0.

## Reject a save, then retry {#save}

The application supplies the callback. Here `calls` starts at zero and `reject` is true only for the simulated rejection. Returning null declines the candidate. On success the returned value becomes the new `edit.Original`.

{{code:save}}

| Action | Draft | Saved | Calls so far |
|---|---:|---:|---:|
| Try to save 0 | 0 | 3 | 0 |
| Enter 2 and choose **Reject save** | 2 | 3 | 1 |
| Choose **Save as B** | 2 | 2 | 2 |

A successful save clears the pending change in this session. [Compare A to B](../playground/?pair=a-b) to see the correction. [Compare r42 to B](../playground/?pair=live-b) to see the one outstanding production change, the timeout. The URL keeps the retry limit saved in B. Reset restores the original snapshots. Navigating away discards unsaved drafts and undo history.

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
