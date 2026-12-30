# Factory Simulator

[日本語](README.ja.md) · [Immutive guides](https://immutive.github.io/Immutive/)

**Edit the same factory settings in a tree or grid, review pending changes, and see why daily output changes.** This standalone Blazor WebAssembly example uses synthetic data and an educational steady-state calculation. Settings and files are processed in your browser; no account or application server is required.

## Try the example

Open [Factory Simulator](https://immutive.github.io/Immutive/examples/factory-simulator/?lang=en). The initial line runs for 480 net minutes, with filling at 100 units/min and packaging at 110. **Overview** shows 48,000 units/day, with filling as the bottleneck.

1. In **Tree**, open the filling machine's product A speed and change 100 to 120. Switch to **Grid**, with **Product rates** selected, and back to Tree. The same field keeps its value and receives focus. Output becomes **52,800 units/day**, and packaging becomes the bottleneck. **Report** shows one setting change and an increase of 4,800 units, or 10%.
2. In Grid, select **Machines** to edit machine names, uptime and power; Product rates edits product codes and speeds. Switch back to Product rates, sort or filter the rows, then enter 0 for the filling rate. The error belongs to the stable row ID. The input remains visible, while the last valid result, 52,800, is marked as held. Follow the error to its field and correct the speed to resume calculation.
3. Apply a valid field or subtree while another field has an invalid input. Only the selected changes enter the committed settings. Other pending inputs remain. Use **Apply branch** on the parent line to commit step order. **Apply all** writes nothing while errors remain.
4. In **Products**, rename a product code together with its line and rate references. Undo and Redo restore the complete operation. **Schedule** edits shifts and breaks. Switching Japanese/English preserves values, input text and history.

For example, change the filling speed to 120 and leave an invalid speed on the packing machine. Apply the filling machine branch. Its speed is saved and the invalid packing input stays in the draft. Each partial apply checks children in both the committed settings and the draft, so removing or adding a speed is part of the machine change. The complete proposed configuration is still validated.

In Tree, remove the filler and select the warning for the step with no machine. Focus moves to the control for adding a machine to that step. Use **Undo** to restore the filler. A conflict labelled **Only when applying separately** arises from applying just part of the draft. Review the related changes and apply them together.

## Review pending changes

Changed fields and their parent rows are marked in the editor. The pending-change list shows the committed value and current input, including text that cannot yet be converted to a number. Use a list entry to return to its field. Restore an existing field to its committed value one item at a time; other pending edits remain. This restoration is itself undoable and may still require related reference changes. Added or removed rows and reordered steps use Undo/Redo or **Discard edits** instead of field restoration.

| State | What it is used for |
|---|---|
| Working input | Tree and Grid share the same settings, pending text, validation and history. The pending list compares these values with committed settings. |
| Last valid preview | Calculated output and Report. While an input is invalid, these retain the last valid result and show that updates are held. |
| Committed settings | The result of applying a valid field, branch or whole configuration. JSON export uses this state. |
| Comparison baseline | The explicitly selected reference for Report; applying settings does not replace it. |

**Report** compares the baseline with the valid preview, including setting paths, stable IDs, additions, removals, moves, units and both results. Its differences can remain after all pending edits have been applied. Select a new baseline explicitly when appropriate. Print the report or save it as PDF through the browser; this does not apply edits or export settings.

JSON export contains **committed settings**. Import requires no pending edits and rejects a stale read if the editor changes while reading a file. Invalid files leave the editor untouched. Undo/Redo covers 80 operations across all tabs. Everything is held in this tab's memory: export before reloading or closing it.

## Edit several grid rows with TSV

1. Choose Product rates or Machines, set the filter and order, and check the rows to edit. The selected rows are taken in their displayed order; names and row positions are not identities.
2. Transfer the selected rows to the TSV field. Use your browser's normal copy and paste commands to edit that text locally, for example in a spreadsheet, and paste it back into the TSV field. The app does not read or write the system clipboard automatically.
3. Keep exactly the selected row count and two tab-separated columns, with no header. Product rates uses **product code, speed**; Machines uses **uptime, power**. Machine names can be edited in the grid but are not part of this two-column transfer. One final newline is allowed.
4. Apply the batch edit. All values must convert and the complete factory must remain valid. A duplicate machine/product pair, missing required rate, invalid value, or any existing held input rejects the whole batch. Successful changes form one Undo/Redo operation and remain pending until applied to committed settings.

For example, add a parallel machine to Filling and sort the Machines grid by descending ID. Select the first and last of the three rows and update two rows of uptime and power together. Only those two machines change. The packer in the middle keeps its settings.

If you edit settings, change the selected rows, switch grid mode, sort or filter after preparing the TSV, prepare it again for the current selection. Rejection leaves settings, pending input and history unchanged. `EditRange` packs just the selected rows into two columns and handles quoting. For example, the formula-like code `=1+1` is copied as `'=1+1` and restored as literal text on paste. Incomplete input can also be copied as text. Values containing tabs or line breaks are excluded.

## StructuralView use cases in this example

| Task | Where to try it |
|---|---|
| Edit the same stable-ID fields through multiple views | Tree and Grid, with field focus carried between them; Overview shows the calculated line and selected machine. |
| Review and recover edits | Field and parent change markers, the pending list, field restoration, validation links, partial apply, Undo/Redo and Discard edits. |
| Change structure and related references | Add or remove tree rows, move steps, and rename a product with its line and rate references. Apply step order through the parent line. |
| Validate a batch as one operation | Selected-row TSV editing; a failed batch keeps every original value. |
| Compare and exchange snapshots | Choose a baseline, inspect Report, apply settings, then export or import JSON. |

These are application-level examples built on StructuralView's generated editing and snapshot comparison. The grid has fixed factory columns; it is not a general spreadsheet or an arbitrary-range grid API. Copying TSV copies values, not rows or subtrees with new identities; there is no duplicate/clone command. External storage, server-side persistence, user permissions, concurrent users and synchronization across browser tabs are not implemented. Virtualized large-grid performance and automatic dependency inference are also outside this example's guarantees.

## Calculation and limits

- Effective machine capacity is speed × uptime / 100. Parallel capacities add within a step; each serial line uses its minimum step capacity. Every tied minimum is a bottleneck. Daily output sums the lines' capacities × net minutes.
- Net minutes are shift durations minus breaks. Times are integer minutes since midnight, 0–1440. Shifts cannot overlap; breaks must fit inside their parent shift and cannot overlap each other. Adjacent intervals and a fully paused shift are allowed.
- Energy is the sum of machine kW × uptime / 100 × net minutes / 60. Spare capacity still consumes operating power. Unit electricity cost is energy × JPY/kWh ÷ output. Zero output gives an undefined unit cost; a zero comparison baseline gives an undefined percentage.
- Calculations use `decimal` without rounding intermediate values to the display. The report displays up to six decimal places. This is a continuous-flow estimate: it does not round production down to whole units or model materials, changeovers, queues, startup energy or random failures.
- Speed must be positive; power and electricity price may be zero. Their maximum is 1,000,000. Uptime is 0–100%. Decimal inputs allow four fractional digits. IDs are unique within each table and range from 1 to 1,000,000,000. Product codes are case-sensitive, 1–24 UTF-16 code units; names are 1–80. Outer whitespace, control characters and invalid UTF-16 are rejected. Names may repeat.
- Maximum rows: 64 lines, 256 steps, 1,024 machines, 4,096 rates, 128 products, 32 shifts and 256 breaks. Each line needs a step, each step a machine, and every machine a rate for its line's selected product. A machine/product pair has one rate.
- JSON uses `{"version":1,"settings":{...}}`, has a 2 MiB UTF-8 limit and rejects missing, null, duplicate or unknown members, unknown versions and invalid settings. Order is preserved; sorting a displayed table does not change stored step order.

## Run locally

Install .NET SDK 11.0.101, check out the full repository, and run from this directory. The example targets .NET 10 and builds the five Immutive libraries from source.

```sh
dotnet publish Browser/FactorySimulator.Browser.csproj -c Release -o Browser/bin/site
python3 -m http.server 5132 --bind 127.0.0.1 --directory Browser/bin/site/wwwroot
```

Open [the local app](http://127.0.0.1:5132/?lang=en). The static HTTP server only serves the published files; calculations and edits run in WebAssembly.

## Verify and read the implementation

```sh
dotnet run --project Checks/FactorySimulator.Checks.csproj -c Release
```

The checks exercise the hand-calculated production examples, validation boundaries, immutable model conversion, JSON rejection, partial apply, conflicts, pending changes and history. Grid checks cover selected-row order, atomic rejection, stale revisions, Undo/Redo and a fixed-seed sequence against independent calculations. For site assembly and the Japanese/English Chromium checks at 390, 768, 1280 and 1920 px, follow the [portal verification instructions](../../portal/README.md). Scope, evidence and remaining work are tracked in [#164](https://github.com/Immutive/Immutive/issues/164) and [#175](https://github.com/Immutive/Immutive/issues/175).

[Model.cs](Model.cs) uses Immutability to check immutable records, ValueCollections for ordered hierarchies and product dictionaries, and an Invariants factory for the parent calendar constraint. StructuralView generates the editable flat rows and compares snapshots. [Editor.cs](Editor.cs) shares one edit session across tabs. It uses `History<State>` from Immutive.StateMachines to restore pending text, committed settings, the last valid draft and the report baseline together. [Calculation.cs](Calculation.cs) always recalculates the complete valid configuration. [Documents.cs](Documents.cs) handles strict JSON. No dependency-inference or incremental-calculation guarantee is claimed.

Changing just the end of a shift still checks product speeds for every machine. With at least 128 machines, validation groups the speed rows by machine ID. The grouping is reused only within the same `Build` call. Returning to the editor preserves the original row order, even when the input groups speeds by product.

[Pending.cs](Pending.cs) compares committed settings with working input and supports individual field restoration. [GridEdit.cs](GridEdit.cs) validates a TSV batch in a temporary generated edit session before making one history entry. [Workspace](Browser/Workspace.razor) connects those operations to the tree, grid and navigation; [GridChecks.cs](Checks/GridChecks.cs) checks the batch behavior independently of the browser.

See [Editing a dictionary through stable rows](Checks/README.md) for an executable comparison of the factory with a rate card whose sites use different key comparers.
