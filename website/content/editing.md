# Editing · Edit an immutable model

Open a **session** on an immutable snapshot. Change a **draft**, keep unfinished text, review the difference and accept a new snapshot only after the application saves it. A console application, your own controls and the optional UI packages can all use this workflow.

For a single known correction, a C# `with` expression may suffice. A session becomes useful when several views must agree on the current input, the undo history, which errors block saving and what remains after a rejected save.

## Change one coordinate without a UI {#point}

Reference [`Immutive.StructuralView.Editing`](../guide/#packages) in the model project. It brings in [Core](../core/), its generator and [Validation](../validation/). Import `Immutive.StructuralView`, the model namespace and, for bindings and diagnostics, `Immutive.StructuralView.Editing`.

<!-- next -->
Use [matching development sources](../guide/#packages). Editing is [under evaluation for v1.0](https://github.com/Immutive/StructuralView/issues/171).
<!-- /next -->

In the [`Data` model](../concepts/#model), add [`GenerateStructureEdits`](../api/generatestructureeditsattribute/) alongside `[GenerateStructureSchema("data")]`. The [input](../concepts/#inputs) `before` contains A (10, 1) and B (20, 2).

{{code:basicEdit}}

**`original` is 10 and `draft` is 15.** The original points remain intact. `BeginEdit` uses a complete schema. A schema narrowed with `Select` could omit dependencies and is rejected. The generated `Fields` bind to the current draft. See [Basic.Edit]({{github}}/website/sample/Basic.cs) for the complete method. `IsChanged` tracks a replacement value, while `HasChanges` covers the session. Setting X back to a value equal to its original under the schema comparer removes the replacement.

| Goal | Start here |
|---|---|
| Add, remove or move elements | [Value lists](#values) or [keyed records](#nested) |
| Keep input that cannot yet be parsed | [Input and validation](#input) |
| Review or discard a set of changes | [History and comparison](#history) |
| Save, handle warnings or resolve a conflict | [Commit](#commit) and [external updates](#external) |
| Build a custom editor | [Row views](#grid), [access and clipboard](#permissions), [notifications](#integrate) |

## Select the second of two equal values {#values}

Change only the second 5 in `[5, 5]` to 6. These values have no IDs, so use a zero-based position. Import `System.Collections.Immutable` for the list type.

{{code:listModel}}

{{code:listEdit}}

Unpack the [sample project]({{base}}sample.zip) and run `dotnet run --project website/sample -- --lists`. The first four lines show the original, draft, Undo and Redo. The last two show the layers below. Both examples are in [Lists.cs]({{github}}/website/sample/Lists.cs).

The original stays `[5, 5]`. The draft contains `[5, 6]`. Call `edit.Undo()` to restore the pair and `edit.Redo()` to apply the change again.

- `ByIndex(1)` looks up the second item in the draft’s **current storage order**. An existing binding follows its item across moves in that draft. Use `Add`, `RemoveAt`, `Move` and `RevertAll` to change the list. Obtain new bindings after removal or a successful save.
- Moving one 5 above the other with `Move(1, 0)` is undoable, even though comparing the snapshots by position yields zero differences. To track a row across snapshots, give it a stable model key.
- A rule on the entire list runs on the rebuilt candidate. Respect access restrictions when reporting a list problem. A grid hosted alone needs an application-provided summary of `session.Problems`.

## Distinguish two points named A {#nested}

The front and back layers each contain a point named A. Identify both the layer and its child.

{{code:layers}}

{{code:nestedEdit}}

Only the back layer’s X changes from 20 to 25. The front layer retains 10. Both keys still work after a move. Keys must be unique within each parent, non-null and stable. A removed original key remains reserved until commit.

For a flat example, start a fresh [`Data` session](#point) with `var session = Data.StructureSchema.BeginEdit(before);` and take `var rows = session.Fields.Items;`. [`EditRows`](../api/editing-editrows-3/) separates changes inside rows from changes to the collection.

{{code:editRows}}

`structural` records A removed from position 0 and C added at position 1. B retains its relative order. `Revert("A")` restores A, then `RevertAll()` resets the list. Read `PendingRows()` for changed fields and invalid text. Inspect `Changes()` for additions, removals and moves, with [before and after positions](../api/editing-rowchange-1/). A move uses `Move(key, newIndex)` on keyed rows.

## Separate text, typed values and rule violations {#input}

The next example uses the [HourRange](../validation/#rules) model. In addition to bounds on each hour, it declares two rules. Start must precede end. An end after 20 produces a warning.

{{code:editModel}}

Run [EditTour.cs]({{github}}/website/sample/EditTour.cs) from the [download]({{base}}sample.zip). It checks the following operations without a UI or a database.

```sh
dotnet run --project website/sample -- --editing
```

{{code:editInput}}

[`SetInput`](../api/editing-editfield-1/#member-setinput) calls your parser. The text `"-"` cannot yet be converted. `parsed` is false, `InvalidText` is `"-"` and the last typed `Value` is still **11**. Dependent rules wait. `HasInvalidInput` blocks construction and saving even when `Problems` is empty.

{{code:editBuild}}

`Set(18)` clears the invalid text. The record accepts `(18, 17)`, so **`built` is true**. The order rule fails. `Validation.Issues` contains one violation and `Problems` contains two field diagnostics. Even a confirmed commit stops before the save callback.

Generated sessions enable declared rules by default. `BeginEdit(original, validation: false)` opts out of those rules. `EnableValidation()` enables them later. Use `Validation` for declared rules and `Problems` for the combined declared, manual and asynchronous diagnostics. [`EditProblem.GetMessage`](../api/editing-editproblem/#member-getmessage) resolves a declared message in the view’s language.

## Undo a group and preview the difference {#history}

{{code:editHistory}}

`start.Revert()` drops that field’s replacement and invalid text. `EnableHistory(5)` starts a new history at this point. The two writes form one synchronous [`Batch`](../api/editing-editsession-2/#member-batch). Undo returns to (9, 17), Redo restores (10, 21). Throwing from the batch rolls back its draft writes. Nested batches are unsupported.

{{code:editDiff}}

`count` is **2**. This compares the candidate against the last accepted snapshot, independently of how many operations produced it. Use `CanUndo` and `CanRedo` for controls. A new edit after Undo drops the redo branch. `edit.Revert()` discards all current draft changes. `EnableHistory(0)` disables history.

## Decide when to save {#commit}

| Call | What it establishes | What can stop it |
|---|---|---|
| [`TryBuild`](../api/editing-editsession-2/#member-trybuild) | Returns a candidate for preview without saving. With no changes, returns the original. | Unconverted text gives false with a `FormatException`. An optional `expected` predicate turns selected construction exceptions into false. Other exceptions propagate. |
| [`CommitAsync`](../api/editing-editsession-2/#member-commitasync) | Checks the draft and constructed candidate, then calls your save function. Returns true only for an accepted snapshot. | No changes, invalid input, outstanding external data, unfinished required checks, errors, warnings or a null save result give false. |
| [`CommitConfirmedAsync`](../api/editing-editsession-2/#member-commitconfirmedasync) | Allows warnings after you present them and obtain confirmation. | All other checks still apply. The method itself does not ask the user. |

This in-memory save function rejects its first invocation and accepts its second. The draft ends at 21, so the initial attempt stops on a warning. **`calls` is still zero.**

{{code:editCommit}}

The sample simulates confirmation and a retry for the same unchanged draft.

{{code:editConfirmed}}

`accepted` is false and `pending` is true. The retry succeeds. `edit.Original` now holds (10, 21), history is reset and the initial `original` still holds (9, 17). Return the actual snapshot accepted by storage, including any server corrections. Reacquire field bindings after success.

A false result alone cannot identify a storage failure. Inspect the session and track whether your callback ran. Cancellation and unexpected exceptions can propagate. The session retains the draft on failure. If a write might have reached storage, check the saved revision before retrying. The application handles authorization, server validation, conflict detection and durability. [File-saving example]({{github}}/examples/EditingStorage/ShipmentFile.cs).

## Check availability and handle a newer snapshot {#external}

{{code:editCheck}}

[`ValidateWith`](../api/editing-editsession-2/#member-validatewith) registers an application callback alongside declared rules. Use `field.Problem(...)` for that draft location or an empty target for the whole session. Registering another callback replaces the earlier one. Instance-based attributes and `IValidatableObject` run on the rebuilt candidate during commit. A clean preview cannot guarantee a clean commit.

[`ValidateWithAsync`](../api/editing-editsession-2/#member-validatewithasync) makes a current check mandatory. The sample simulates a booking service. At 10 the check is `Completed` **with an error**. Read `Problems`. Changing the start invalidates old results. Call `ValidateAsync` again before saving.

| [`AsyncState`](../api/editing-editcheckstate/) | Application action |
|---|---|
| `Disabled` | No asynchronous check is configured. Pass null to detach one. |
| `Required` | Resolve local errors, then run the check. |
| `Pending` | Wait. Superseded results cannot overwrite a newer draft. |
| `Completed` | Review problems. Errors still block saving. |
| `Failed` | Handle the exception and retry. Cancellation of the current check returns to `Required`. |

{{code:editExternal}}

`ObserveExternal` compares the supplied instance with the original by reference. A different instance becomes `ExternalUpdate`. The local start remains 11 and saving is blocked. Compare the draft with the incoming value before offering a choice. [`ReloadExternal()`](../api/editing-editsession-2/#member-reloadexternal) discards the draft and history, installs (8, 16) and invalidates old bindings. The application decides how to merge conflicting changes.

## Sort a view without reordering storage {#grid}

Return to the original two points. A [`RowView`](../api/editing-editsession-2/#member-rowview) can filter, sort and group a session table. Here the filter leaves both points. Check for an empty result before indexing in your own application.

{{code:editViews}}

Use the generated [`Editor()`](../api/editing-editdefinition-2/) when a component needs both `Schema` and the session factory `Begin`. Here `editor.Begin(before)` gives the same starting state as `BeginEdit(before)`.

B is first on screen because its X is 20. A is still first in storage. `Rows()` captures membership and order but the fields remain live. Call it again after edits. The overload without a sort key keeps storage order before grouping. Ties keep storage order and groups follow first occurrence. `Project(rows)` returns null for another table and an empty list for no matches. Use only permitted data in group names.

## Bind custom controls and enforce view permissions {#permissions}

{{code:editAccess}}

[`Bind`](../api/editing-editfield-1/#member-bind) gives a control an [`EditCell`](../api/editing-editcell/) with a live access policy, formatter and parser. Without a parser it permits at most reading. Copy yields `"20"`. Pasting 5 moves B below A on screen while the binding still refers to B. After the policy change, `canCopy` is false, paste is denied and `Copy()` returns null.

| [`EditMode`](../api/editing-editmode/) | Display | Focus | Input |
|---|---|---|---|
| `Hidden` (default) | No | No | No |
| `Disabled` | Yes | No | No |
| `ReadOnly` | Yes | Yes | No |
| `Editable` | Yes | Yes | With a parser |

[`EditAccess.Restrict`](../api/editing-editaccess/#member-restrict) combines parent and child limits. Copy needs focus and `AllowCopy`. Direct `Input` retains invalid text. An [`EditRange`](../api/editing-editrange/) freezes a nonempty rectangle in display order. Rebuild it after the selection or baseline changes. `Paste` applies the whole tab-separated rectangle or rolls back. [`PasteResult`](../api/editing-pasteresult/) distinguishes `Applied`, wrong shape, denial, invalid values and stale bindings.

{{code:editColumn}}

`All()` identifies a column across rows. `FieldId` rejects a specific row selector. [`GroupColumn`](../api/editing-editsession-2/#member-groupcolumn) lets a custom table summarize a group. `Format` provides no text for missing, invalid or copy-restricted cells. The summary is “—” here and becomes “5” when copying is allowed. View permissions cannot prevent direct access to the model or `Set`. Enforce data access and save permissions in the application.

## Connect more than one view {#integrate}

Share one session. In the sample, `RevertAll()` first restores A and B. Changing A’s X to 25 updates a second preview from B to A.

{{code:editObserve}}

[`Changed`](../api/editing-editsession-2/#member-changed) runs synchronously on the notifying thread. Serialize writes, marshal UI updates to the appropriate thread, avoid writes while `IsSaving` and unsubscribe on disposal. Call `Refresh()` when permissions or another external condition changes. This also invalidates cached checks.

- **Generic editors.** For known models use `Fields` directly. For a reusable renderer, pass an [`IEditVisitor`](../api/editing-ieditvisitor/) to `IEditFields.Visit`. Handle editable values, deferred display values, groups and tables separately. `EditMember.Id` identifies a placement and `Address` identifies the draft location including its row. [Visitor example]({{github}}/tests/EditingContracts/Program.cs).
- **Model constraints.** Generated editing supports scalars, required groups, and non-null `ImmutableArray<T>` or `IReadOnlyList<T>` collections of supported scalars or keyed rows. Keep the entire graph immutable and acyclic. Unkeyed records need keys. Use [`StructureConstructor`](../api/structureconstructorattribute/) to select the public constructor or [`StructureFactory`](../api/structurefactoryattribute/) on a public static method taking the original first to retain private state. Match parameters to member names and types. [Both patterns]({{github}}/examples/EditingDomain/Shipment.cs).
- **Cost.** The draft tracks changed branches and can reuse untouched objects. Rebuilding a changed list allocates a new sequence. Bounded history copies draft state. The preview can reuse clean original rows and rule outcomes for unchanged inputs. Paste and commit check all rows when validation is enabled. [Measurements](../performance/) · [Validation checks]({{github}}/tests/EditingContracts/DeclaredValidation.cs).

<!-- ui -->
[Compare the UI packages](../ui/) for controls that handle session notifications.
<!-- /ui -->

<!-- blazor -->
[Blazor](../blazor/) can attach to the session or own it. For WebAssembly, load the required satellite assemblies before switching languages. [Host example]({{github}}/eng/BlazorModes/Host/App.razor).
<!-- /blazor -->
<!-- wpf -->
[WPF](../wpf/) can use `StructureEditor.Create(session)` on the UI thread. Dispose the editor when done.
<!-- /wpf -->
<!-- winforms -->
[WinForms](../winforms/) can use `StructureEditor.Create(session)` on the UI thread. Dispose the editor when done.
<!-- /winforms -->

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
