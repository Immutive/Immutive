# Configuration Editor

[日本語](README.ja.md) · [Product guides](https://immutive.github.io/Immutive/)

**Change worker limits and queue allocations together, then save only a valid configuration.** The Blazor Server and standalone WebAssembly hosts share the same editor.

[Orders & inventory](../BusinessDataManagement/) covers large catalogues and cross-order reservations. Import checks the saved revision even when undo restores the original settings.

## Try it

[Open the editor in your browser](https://immutive.github.io/Immutive/examples/configuration-editor/?lang=en). Lower Capacity from 10 to 7. The two queues need eight slots, so Save stays disabled. Set Capacity to 8 and select Review. The previous value (10) and the new one (8) appear side by side. Select the field name to return to its input. Switching languages keeps the draft and history.

## Run locally

Install SDK 11.0.101 and the ASP.NET Core 10 runtime. Check out the full repository and run this command in this folder. The project builds all libraries from source.

```sh
dotnet run -c Release --urls http://127.0.0.1:5129
```

Open the [editor](http://127.0.0.1:5129/?lang=en). This time, change the limit and both queues together.

1. **Change Capacity from 10 to 4** and press Tab. The eight-slot total exceeds the limit. Capacity and both Slots cells show the error. The first queue alone needs five slots. Raise Capacity to 5 to clear that individual error. The combined excess still blocks Save. The saved settings still show 8 / 10.
2. Set Slots to 3 and 1. Review the changes, return to editing, then save. The saved settings now show **4 / 5**.
3. Select Previous save, then Next save. These controls navigate saved configurations. Undo and Redo operate on the draft. Select a queue by ID and move it. Saving changes the dispatch cycle. Changing only the capacity or a name skips that calculation.
4. Export JSON downloads the saved settings. Import JSON immediately applies a valid file. If you select a file while typing, the editor keeps your changes in the draft. Save or reset pending edits before importing. Choose Cancel import while the file is being read to keep the current settings. A pending edit or save also cancels the import, even if Undo restores the original value.

**Save keeps data in memory for this session.** Export a file before reloading the page. History covers 20 saved changes and 40 draft edits. This local example uses synthetic data. It provides no authentication, shared storage, secret management or actual job execution.

## Run in the browser

To run the same editor without an application server, publish the [WebAssembly host](Browser/) from this folder and serve its static files.

```sh
dotnet publish Browser -c Release -o Browser/bin/site
python3 -m http.server 5130 --bind 127.0.0.1 --directory Browser/bin/site/wwwroot
```

Open the [browser editor](http://127.0.0.1:5130/) and try the steps above. Edits, history and file imports stay in the tab. Export JSON to transfer settings between hosts. Reloading discards unsaved and saved state alike.

With Playwright and Chromium installed, run `python3 verify.py http://127.0.0.1:5130/` in another terminal. After loading the editor, the test takes the browser offline and runs the same checks as the server version. This does not test offline startup.

## JSON and limits

Minimum and capacity are 1–64. Minimum cannot exceed capacity. A configuration has 1–32 queues with 1–64 slots each. Their sum cannot exceed capacity. IDs are unique positive integers. Order matters. Names may repeat and must contain 1–40 valid UTF-16 code units without control characters or leading or trailing whitespace.

Try setting capacity to 65 and assigning 33 and 32 slots to two queues. The capacity and both slot counts have separate error links. Move a queue and use its link to return to the same field. Set capacity to 64 and reduce 32 to 31 to save.

Import this version 1 file to set a minimum of one worker. Export writes version 2 with both limits in `pool`.

```json
{"version":1,"capacity":5,"queues":[{"id":7,"name":"Jobs","slots":4}]}
```

```json
{"version":2,"pool":{"minimum":1,"capacity":5},"queues":[{"id":7,"name":"Jobs","slots":4}]}
```

Import rejects files over 32 KiB, unknown versions, missing, duplicate or unknown fields and invalid configurations. Keys are case-sensitive. When the total exceeds capacity, the import message shows how many slots the queues need. Failed imports and equal values leave history unchanged.

If two queues share an ID and one requests 65 slots, `Settings.Evaluate` reports both the duplicate ID and the invalid slot count against the queue list. Once you correct the ID, the remaining slot error points to its row.

## Read the implementation

- [Model.cs](Model.cs) separates incomplete edits in `Draft` from accepted `Settings`. Immutability warnings fail the build. Invariants generates `Budget.TryCreate` for the limits and total. ValueCollections supplies ordered equality through `ValueArray`.
- [Workspace.razor](Workspace.razor) connects a StructuralView session generated from the C# types to a form and grid. The standard Capacity input uses `Hint` for “/ 64” and `InputMode` for the numeric keyboard. The application maps violations to cells, translates labels, manages IDs and calculates the total. It converts between `ImmutableArray` in the editor and `ValueArray` in the saved settings.
- [DraftRules.cs](DraftRules.cs) shows one violation on three cells when queues request 5 and 3 slots against a capacity of 7. The rule declares both `Allocated` and `Capacity` in `Members`, so the app includes the capacity path alongside the contributing queue IDs. When the sum exceeds 64, raising Capacity cannot fix it. Only the contributing Slots cells show that total error. Select an error to return to its cell, even after moving the row. Unparseable slot counts defer the total check while the minimum and capacity check remains active. Save and import rerun the same rules on the whole draft. `Settings.Evaluate` returns either accepted settings or the reasons and affected paths in one pass.
- [Documents.cs](Documents.cs) uses System.Text.Json for import, migration and export. StateMachines’ `History<Settings>` tracks the last 20 saved changes and advances the revision on save, undo and redo. The editor skips equal settings before calling `Record`, preserving redo. It rebuilds the dispatch cycle only when queue IDs, order or slots change.

## Verify

```sh
dotnet run -c Release -- --check
dotnet run -c Release -- --compare
dotnet run -c Release -- --compare snapshots  # Compare row reconstruction and snapshot conversion
```

[Snapshot measurements (Japanese)](comparison.ja.md#設定と注文の行の再構築) show conversion costs and how many unchanged rows each approach shares.

The [model comparison](comparison.ja.md) found that the handwritten .NET implementation allocated less memory. The report covers generated code, handwritten lines and the limits of the comparison. The [editor comparison](comparison.ja.md#親の上限変更と読込の競合) checks JSON export and repeated diagnostics. UI timings are outside its scope.

With the app running, optionally run `python3 verify.py` with Python Playwright and Chromium installed. The [browser test](verify.py) checks both languages, four viewport widths, rapid clicks, individual cell errors, atomic edits, review, history, migrations and file round trips. It pauses a real file read to test cancellation and overlapping edits, undo and save.
