# Editing · Edit an immutable model

Keep unfinished input, [undo changes](#history) and [retry a rejected save](#commit) **without changing the original**. Share one editing session across your own controls or use it in a console app. For one known correction, a C# `with` expression may suffice.

## Change one coordinate without a UI {#point}

Reference [`Immutive.StructuralView.Editing`](../guide/#packages) in the model project. This depends on [Core](../core/), its generator, [Validation](../validation/) and, through Validation, [Invariants](../invariants/).

<!-- next -->
Check the [editing requirements](https://github.com/Immutive/Immutive/issues/9) and use [matching sources](../guide/#packages).
<!-- /next -->

Add [`GenerateStructureEdits`](../api/generatestructureeditsattribute/) alongside `[GenerateStructureSchema("data")]` on [`Data`](../concepts/#model). The [input](../concepts/#inputs) `before` contains A (10, 1) and B (20, 2).

{{code:basicEdit}}

**A’s X is 10 in the original and 15 in the draft.** Setting X back to 10 clears the replacement under the schema’s equality rule.

| What do you need? | Read or call |
|---|---|
| Original snapshot | `edit.Original` holds the last accepted model. |
| Current draft | `edit.Fields` exposes typed values. Check `x.IsChanged` for this field, `edit.HasChanges` for the session and [`HasInvalidInput`](#input) for unconverted text. |
| Preview | [`TryBuild`](#commit) fails on unconverted input. A candidate that builds can still fail validation. |
| Accepted model | After a [successful commit](#commit), `edit.Original` holds the snapshot returned by your save function. |
| Discard a change | [Revert a field, undo an operation or reset the draft](#history). |

<details><summary>Imports, full schema and supported models</summary>
<p>Import <code>Immutive.StructuralView</code> and the model namespace. Add <code>Immutive.StructuralView.Editing</code> for bindings and diagnostics. <code>BeginEdit</code> rejects a schema narrowed by <code>Select</code> because it could omit dependencies. See <a href="{{github}}/website/sample/Basic.cs">Basic.Edit</a>.</p>
<p>Keep the graph immutable and acyclic. Generated editing supports scalars, required groups and non-null <code>ImmutableArray&lt;T&gt;</code> or <code>IReadOnlyList&lt;T&gt;</code> collections of supported scalars or keyed rows. Use <a href="../api/structureconstructorattribute/">StructureConstructor</a> to select a public constructor. To preserve private state, mark a public static method taking the original first with <a href="../api/structurefactoryattribute/">StructureFactory</a>. Match member names and types. <a href="{{github}}/examples/EditingDomain/Shipment.cs">Both patterns</a>.</p>
</details>

[Try a rejected save in the Playground](../playground/?tab=edit) · [Bind your own controls](#permissions)

## Select the second of two equal values {#values}

For `[5, 5]`, `ByIndex(1).Set(6)` changes only the second value. The draft becomes **[5, 6]**, Undo restores **[5, 5]** and Redo reapplies **[5, 6]**. The original stays unchanged.

<details><summary>Value list model and edits</summary>
<p>Import <code>System.Collections.Immutable</code>.</p>
{{code:listModel}}
{{code:listEdit}}
<p><code>ByIndex</code> uses the draft’s current storage order, starting at 0. Bindings follow items across moves. Use <code>Add</code>, <code>RemoveAt</code>, <code>Move</code> and <code>RevertAll</code>. Reacquire bindings after removal or a successful save.</p>
<p>Swapping the two equal values with <code>Move(1, 0)</code> is undoable even though a positional comparison finds zero differences. Use stable keys across snapshots. Rules on the whole list run on the rebuilt candidate. In a standalone grid, show a permission-filtered summary of <code>session.Problems</code>.</p>
</details>

Unzip the [sample]({{base}}sample.zip) and run `dotnet run --project website/sample -- --lists` for both [list examples]({{github}}/website/sample/Lists.cs).

## Distinguish two points named A {#nested}

Select the layer first, then the point. **back/A.X** changes from 20 to 25. **front/A.X** stays 10, even after moving the back layer to the front.

<details><summary>Find a child by both keys</summary>
{{code:layers}}
{{code:nestedEdit}}
</details>

Keys must be stable, non-null and unique within each parent. A removed original key stays reserved until commit.

<details><summary>Track row edits separately from additions, removals and moves</summary>
<p>With a fresh <a href="#point">Data session</a>, set <code>var rows = session.Fields.Items;</code>.</p>
{{code:editRows}}
<p>On <a href="../api/editing-editrows-3/">EditRows</a>, <code>PendingRows()</code> finds changed fields and invalid text. <code>Changes()</code> reports <a href="../api/editing-rowchange-1/">positions</a> for additions, removals and moves. Here A leaves position 0 and C enters position 1. B retains its relative order. <code>Revert("A")</code> restores A and <code>RevertAll()</code> resets the list. Use <code>Move(key, newIndex)</code> to move keyed rows.</p>
</details>

## Distinguish invalid input from a rule violation {#input}

An [appointment](../validation/#rules) must start before it ends. An end after 20 produces a warning. Run [EditTour.cs]({{github}}/website/sample/EditTour.cs) from the [download]({{base}}sample.zip) with `dotnet run --project website/sample -- --editing`.

{{code:editModel}}

{{code:editInput}}

**Conversion failed.** [`SetInput`](../api/editing-editfield-1/#member-setinput) returns false. `InvalidText` holds `"-"` and `Value` stays **11**. Dependent rules wait. Even with empty `Problems`, `HasInvalidInput` blocks building and saving.

For manual validation in `ValidateWith`, use `TryGetInputValue` for each dependency. Here `available` is false. Ignore the out value and defer just that rule. A quantity that fails conversion holds up its product’s sum. Other products can still be checked. A field you have not edited returns its original value. An accepted null or zero also returns true. Conversion does not check domain rules. Use `IsChanged` to detect a replacement under the schema’s equality rule.

Before switching records, check `edit.HasPendingChanges`. It includes both typed changes and unconverted text. Undoing back to the original can leave Redo available without a pending change. Check `IsSaving`, `ExternalUpdate` and application work such as importing a file separately. A rejected save keeps the draft.

{{code:editBuild}}

**Construction succeeds.** `Set(18)` clears the text. `TryBuild` returns true for (18, 17). The order rule produces **one** issue in `Validation.Issues` and **two** field diagnostics in `Problems`. [Both commit methods](#commit) block the save.

## Mark several rows for one violation {#targets}

Queues 41 and 9 need 5 and 3 slots in a pool of 7. Report **one overrun** and mark **three fields** where the user can fix it. Import `Immutive.StructuralView.Editing` and use the schema member IDs, which here match the property names.

{{code:targetModel}}

{{code:targetEdit}}

`problems` contains the same `Total` message for the capacity, then the slots of queues 41 and 9. Raising capacity to 8 clears all three. An unfinished number postpones the sum. Run [EditTour.cs]({{github}}/website/sample/EditTour.cs) with `--editing` to check both cases.

* Keep the rule, message arguments and contributing keys with the application. Count violations before calling [`Problems`](../api/editing-edittargets/#member-problems). Recheck the rule on save and import.
* [`Rows`](../api/editing-edittargets/#member-rows) copies a nonempty sequence of keys. It puts the optional related field first and expands row paths only when you read them. Pass the full table path including any parent keys. For a single path use [`At`](../api/editing-edittargets/#member-at). Here an empty pool with a negative limit only implicates capacity.
* Recompute the keys in `ValidateWith` after edits, including Undo and Redo. A deleted key can later identify another row. Check [permissions](#permissions) for all contributors. Only include a total in the message if every view may display it.

When upgrading, rebuild the model project with the matching generator. Older generated fields cannot resolve these paths. If any path fails to resolve, the whole set produces one restricted diagnostic with no message. Skip navigation when you cannot identify an authorized cell.

### Did only the capacity change? {#checkpoint}

In [EditTour.cs]({{github}}/website/sample/EditTour.cs), the queues still need **8 slots**. A display that sums only the allocations can keep that total when the user edits the capacity alone.

{{code:editCheckpoint}}

`onlyCapacity` is **true**. The limit check still needs the new capacity. Changing queue 41’s allocation as well makes [`GetSingleChangedFieldId`](../api/editing-editsession-2/#member-getsinglechangedfieldid) return `null` for the same [checkpoint](../api/editing-editcheckpoint/).

Take a [checkpoint](../api/editing-editsession-2/#member-capturecheckpoint) with the result you plan to reuse. Use the usual calculation when you get `null`, including after no edit, multiple edits, invalid input, a batch, Undo, Redo or `Refresh()`. A table field ID identifies a column across all rows. Check validation and external dependencies separately.

## Enter seconds and store integer milliseconds {#units}

**1,500 ms appears as 1.5 s. Enter 2.25 s and the draft holds 2,250 ms.** The original still holds 1,500 ms. Register the two typed functions in [EditConversions](../api/editing-editconversions/). Formatting only affects display.

{{code:unitModel}}

{{code:unitEdit}}

Use the same schema instance to start all sessions that share a conversion. Register a new conversion after deriving a schema, even when the two schemas use the same field IDs. A different schema could assign the ID to another field.

Run [EditTour.cs]({{github}}/website/sample/EditTour.cs) with `--editing`. A representative field configures the whole column in the same schema. Bind fresh fields after saving. Omitting the inverse makes the cell read-only.

| Action | Result |
|---|---|
| Format 1,501 ms to one decimal place and save another field | The stored value remains 1,501 ms. Comparison and review use storage values. |
| Enter `0.0005` | The value cannot round-trip through whole milliseconds. `InputError` is `Inexact`. The last valid value remains 2,250 ms. |
| Enter `-` or `2147483.648` | Incomplete input gives `Format`, an out-of-range value gives `Overflow`. Both block saving. |
| Switch to milliseconds while input is invalid | The field shows the last valid value. `InvalidText` and `InvalidUnit` retain the spelling and `s`. Switch back to correct it. |

Give each unit a distinct identifier. This example accepts a decimal point. With `de-DE`, enter `2,25`. Use `decimal` for exact decimal quantities and pure functions covering your model’s range. A custom parser can signal malformed input with `FormatException` and overflow with `OverflowException`. Other exceptions propagate. Parse without rounding and decide explicitly how empty input maps to a nullable value.

For a conversion through `Half`, `float` or `double`, the built-in parser also checks that round-trip formatting preserves the significant digits you entered. For example, `2.2500000000000001` cannot be kept as a `double`. A nonzero input that becomes zero is inexact. Binary floating-point arithmetic still has finite precision. A custom parser is responsible for detecting loss in the original text.

## Revert a value, undo or redo a change {#history}

| Goal | Call | Effect |
|---|---|---|
| Reset a field | `start.Revert()` | Remove its replacement and invalid text. |
| Reset the whole draft | `edit.Revert()` | Discard all pending changes. |
| Undo the last operation | `edit.Undo()` | Restore the previous draft if `CanUndo`. |
| Redo that operation | `edit.Redo()` | Restore it if `CanRedo`. A new edit clears redo. |

History starts off. `EnableHistory(5)` starts a new history from this draft. `EnableHistory(0)` clears and disables it.

{{code:editHistory}}

The synchronous [`Batch`](../api/editing-editsession-2/#member-batch) counts as **one operation**. Undo restores (9, 17), Redo restores (10, 21). An exception rolls back the batch. Nesting is unsupported.

<details><summary>Compare the candidate with the original · two changed fields</summary>
{{code:editDiff}}
</details>

## Preview, save or confirm a warning {#commit}

**[`TryBuild`](../api/editing-editsession-2/#member-trybuild) only tests construction.** For this [appointment](#input), assume no external update or pending checks. The last column shows when your save function can run.

| Draft | TryBuild | Validation | Save callback |
|---|---|---|---|
| (9, 17) unchanged | true, original | No issues | Skipped |
| (11, 17) | true | No issues | On commit |
| `"-"` after 11 | false | Dependent rules wait | Blocked by input |
| (18, 17) | true | Order error | Blocked even with confirmation |
| (10, 21) | true | Warning only | After confirmation |

[`CommitAsync`](../api/editing-editsession-2/#member-commitasync) stops on warnings. Show the warnings, obtain confirmation and call [`CommitConfirmedAsync`](../api/editing-editsession-2/#member-commitconfirmedasync) on the same draft. Both methods check the draft and candidate. Instance-based attributes and `IValidatableObject` can still block the save after construction.

<details><summary>Save function and the first attempt with CommitAsync</summary>
{{code:editCommit}}
</details>

The sample simulates confirmation. Its in-memory `Save` rejects the first call and accepts the second.

{{code:editConfirmed}}

| Attempt for (10, 21) | Calls so far | Outcome |
|---|---:|---|
| Ordinary commit | 0 | false, warning |
| Confirmed commit | 1 | Save returns null. Commit returns false and keeps the draft. |
| Confirmed retry | 2 | Save returns (10, 21). Commit returns true. |

Return the actual accepted snapshot, including server corrections. Success resets history and replaces `edit.Original`. Reacquire bindings. The initial `original` stays (9, 17).

Changing a child’s end time may reveal a missed parent deadline only when the factory runs. With validation enabled, a commit or `ValidateAsync` stops before saving or contacting the remote validator. The failure stays visible until the next edit. The exception lacks the full path, so `Validation.Issues` targets `$` and `Problems` has an empty `Target`. Show `GetMessage(culture)` in the form’s error summary.

<details><summary>Construction exceptions, conflicts and retries</summary>
<p><code>TryBuild</code> reports unconverted text with false and a <code>FormatException</code> in the error output. For models with <a href="../invariants/#create">checked factories</a>, construction still checks invariants with <code>validation: false</code>. A violation makes <code>TryBuild</code> return false with an <code>InvariantException</code> in the error output. The save callback does not run. The optional <code>expected</code> predicate converts selected construction exceptions to false. Others propagate.</p>
<p>A false commit can occur before storage runs. Check whether your callback ran. An <a href="#external">external update or unfinished required check</a> blocks both methods. Cancellation and unexpected exceptions can propagate. Failure leaves the draft intact. Check the stored revision before retrying an uncertain write. The app owns authorization, server validation, conflicts and durability. <a href="{{github}}/examples/EditingStorage/ShipmentFile.cs">File example</a>.</p>
</details>

## Check availability and handle external updates {#external}

| Check | Input | Example result |
|---|---|---|
| [`ValidateWith`](../api/editing-editsession-2/#member-validatewith) | Draft fields, synchronously | Start 7 violates opening hours. The remote check waits. |
| [`ValidateWithAsync`](../api/editing-editsession-2/#member-validatewithasync) | Immutable candidate, on `await session.ValidateAsync()` | Start 10 is already booked. The check completes **with an error**. |

{{code:editCheck}}

Registering a new callback replaces the previous one of that kind. Use `field.Problem(...)` for a field or an empty target for the session. A configured async check must finish for the current draft before saving.

| [`AsyncState`](../api/editing-editcheckstate/) | What to do |
|---|---|
| `Disabled` | No check configured. Pass null to detach one. |
| `Required` | Resolve invalid input, local errors and external updates. Call `ValidateAsync` again after changes. |
| `Pending` | Wait. Superseded responses are ignored. |
| `Completed` | Inspect `Problems`. Errors block saving. Warnings require confirmation. |
| `Failed` | Handle the exception and retry. Cancelling a running check returns it to `Required`. |

In the [stock transfer example]({{github}}/tests/EditingContracts/NestedRows.cs), two branches hold **11 and 9** units under a shared limit of **20**. Change the quantities to **12 and 10** and raise the limit to **22** in one `Batch`. One undo restores all three values. Pasting the same quantities with a limit of **21** rejects the entire paste.

If a `Changed` handler calls `Refresh()` when saving starts, a configured async check becomes `Required`. Neither commit method calls the save callback. Keep the draft, run `ValidateAsync()` again and review any warnings before retrying. If the write has already started, the storage layer must check the current conditions.

{{code:editExternal}}

`ObserveExternal` compares references. A different instance becomes `ExternalUpdate`, keeps the local start at **11** and blocks saving. Compare before merging. [`ReloadExternal()`](../api/editing-editsession-2/#member-reloadexternal) discards the draft and history, accepts (8, 16) and invalidates old bindings. Reapply any changes the app chooses to retain.

## Filter and sort a grid without reordering storage {#grid}

For the two original points, [`RowView`](../api/editing-editsession-2/#member-rowview) keeps positive X values and sorts them in descending order.

{{code:editViews}}

**B (20) appears first. A (10) stays first in storage.** `Rows()` captures order and membership while the fields stay live. Call it again after edits. Check for empty results before indexing.

Reuse `view` for header commands and a separate summary. The next operation keeps **only B**. `Clear()` restores the initial query.

{{code:headerQuery}}

**Match several values in one column.** [`FilterAny`](../api/editing-editrowview/#member-filterany) accepts up to 100 exact inputs. Here **only A** matches. The accepted list still contains 30, even though no row has that value.

{{code:multipleValues}}

Pass a `null` element for a missing value, `""` for an empty string and `"null"` for the literal text. Equivalent values count as one. If `FilterValues(x)` is empty, read `FilterText(x)` for a single condition. An empty input list clears that column. An invalid value or more than 100 inputs leaves the previous filter in place.

Conditions on different columns are combined with AND. Use the storage type and display culture for numbers and dates. Filters support comparisons, `null`, `!null` and substring matching such as `~pen`. Clear with empty input. Invalid input preserves the last filter. For a millisecond column showing 2.25 seconds, enter `>=2250`. Sorting and grouping also use unrounded storage values. Ascending order places null first and preserves query order on ties. Each `GroupBy` adds a level.

Pass the current access, row visibility and culture to `Project`. `Rows()` includes collapsed and off-screen matches. Apply application permissions before aggregating. Refresh on both `view.Changed` and `session.Changed`, then unsubscribe when done.

For [nested rows]({{github}}/tests/EditingContracts/NestedRows.cs), select the parent by key in the `RowView` callback. After the parent is removed, `Project` returns null for the remaining tables. Undo restores the child view, including its sort order. Call `Rows()` only while its parent exists. Bind fields again after reloading an external snapshot.

<details><summary>Connect an external grid and compute totals across pages</summary>
<p>Keep the user's column choices outside the draft. For a column the user may read and copy, apply the row allowlist before building value choices, counts and totals. Here A and B give 2 rows, a sum of 30 and a mean of 15. With no matches the mean is null.</p>

{{code:gridSummary}}

<p>Keep the schema field ID and filter text in the host, together with the culture used to parse the filter. On restore, recheck permissions and column availability before applying a saved condition. This example restores one descending key. Ignore a failed restore and omit restricted rows on <em>every</em> subsequent projection. Use the external grid’s own layout and selection controls. Never treat a visible index as the storage key.</p>

{{code:gridAdapter}}

</details>

<details><summary>Session factories, grouping and projections</summary>
<p>The generated <a href="../api/editing-editdefinition-2/">Editor()</a> pairs <code>Schema</code> with a session factory. <code>editor.Begin(before)</code> starts like <code>BeginEdit(before)</code>. Without a sort key, rows keep storage order before grouping. Ties keep storage order. Groups follow first occurrence. Use only permitted data in group names. <code>Project(rows)</code> returns null for another table and an empty list for no matches.</p>
</details>

### Search the ID or path of a route {#search-columns}

Use `before` from the [service example](../examples/#review) with `GenerateStructureEdits` on `Service`. Both routes are visible. For [`Search`](../api/editing-editrowview/#member-search), pass only the IDs of text columns the user can read and copy.

{{code:searchRoutes}}

**`STAT` finds `health`** through its path `/status`. Its timeout is 500 ms, so adding the 1,000 ms minimum leaves **no rows**. The numeric timeout column cannot be searched. The replacement returns `false` and [`SearchText`](../api/editing-editrowview/#member-searchtext) stays `STAT`. Passing `null` or `""` clears only the search, leaving **`pay`**.

Search matches literal text in any selected column, ignoring case in the input culture. All column filters still apply. A search with no columns or an unknown column returns `false` and keeps the previous search. Call `Project` with current permissions on each refresh. If any search column loses copy access or fails to compute a value, the whole search is cleared.

## Bind a control and limit input or copying {#permissions}

[`Bind`](../api/editing-editfield-1/#member-bind) gives a control an [`EditCell`](../api/editing-editcell/) with a live policy, formatter and optional parser. [`Restrict`](../api/editing-editaccess/#member-restrict) applies the tighter parent or child limits.

| [`EditMode`](../api/editing-editmode/) | Display and focus | Copy | Input |
|---|---|---|---|
| `Hidden` (default) | Neither | No | No |
| `Disabled` | Display only | No | No |
| `ReadOnly` | Both | If `AllowCopy` | No |
| `Editable` | Both | If `AllowCopy` | With a parser |

{{code:editAccess}}

Copy yields **20**. Pasting **5** moves B below A on screen. The binding still points to B. After `Refresh()`, `ReadOnly` blocks pasting and `AllowCopy: false` makes `Copy()` return null. These settings govern the view. Authorize data access and saves in the app, including direct calls to `Set`.

<details><summary>Direct input, rectangular paste and group summaries</summary>
<p><code>Input</code> retains invalid text. An <a href="../api/editing-editrange/">EditRange</a> freezes a nonempty rectangle in display order. Rebuild after selection or baseline changes. All cells must allow copying. A tab-separated paste applies in full or rolls back. <a href="../api/editing-pasteresult/">PasteResult</a> distinguishes success, wrong shape, denial, invalid input and stale bindings.</p>
{{code:editColumn}}
<p>Use <code>All()</code> for a column. <code>FieldId</code> rejects a specific row. <a href="../api/editing-editsession-2/#member-groupcolumn">GroupColumn</a> summarizes a group. <code>Format</code> withholds missing, invalid and copy-restricted cell text. The summary changes from “—” to “5” when copying is allowed.</p>
</details>

## Connect multiple views {#integrate}

Share one session. After `RevertAll()` restores A and B, changing A’s X to 25 also changes the second preview’s first point from **B to A**.

{{code:editObserve}}

[`Changed`](../api/editing-editsession-2/#member-changed) runs synchronously on the notifying thread. Serialize writes, wait while `IsSaving`, dispatch UI updates to the UI thread and unsubscribe on disposal. Call `Refresh()` when permissions or external conditions change. This invalidates cached checks.

<details><summary>Generic renderers and costs</summary>
<p>Use <code>Fields</code> for known models. For a reusable renderer pass an <a href="../api/editing-ieditvisitor/">IEditVisitor</a> to <code>IEditFields.Visit</code>. Handle editable fields, deferred display values, groups and tables separately. <code>EditMember.Id</code> identifies a placement and <code>Address</code> includes the row. <a href="{{github}}/tests/EditingContracts/Program.cs">Visitor example</a>.</p>
<p>The draft tracks changed branches and can reuse untouched objects. Rebuilding a changed list creates a new sequence. History copies draft state. A preview can reuse clean original rows and results for unchanged inputs. Paste and commit check all rows with validation enabled. <a href="../performance/">Measurements</a> · <a href="{{github}}/tests/EditingContracts/DeclaredValidation.cs">Validation checks</a>.</p>
</details>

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

## Try the same rule on an import and a draft {#validate}

The [payment service](../examples/#service) declares `[Range(1, 5)]` on `MaxAttempts`. First validate an imported limit of **0**.

{{code:validate}}

`validation.IsValid` is false. The single range error uses the [shared `Range` template](../validation/#messages). Add `Retry_MaxAttempts_Range` to override it for this field.

| In a generated session | What to check |
|---|---|
| `Validation` | Declared rules run by default. `BeginEdit(original, validation: false)` disables them. `EnableValidation()` enables them later. |
| `Problems` | Field and session diagnostics, including [application and remote checks](#external). Use [`EditProblem.GetMessage`](../api/editing-editproblem/#member-getmessage) for declared messages in the view’s language. |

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

[Compare A to B](../playground/?pair=a-b) to see the correction. [Compare production r42 to B](../playground/?pair=live-b) to see the remaining timeout change. Production stays at r42. The URL keeps the retry limit and timeout saved in B. **Reset** restores the original inputs. Leaving the page discards unsaved edits and undo history.

In the same editor, enter `0.0005` seconds for the timeout. The editor keeps the input and blocks saving because the duration is not a whole number of milliseconds. Correct it to `2.25` seconds, save as B, then check that **Changes** shows `2250` for `TimeoutMs`.
