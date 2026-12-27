# Factory Simulator

[日本語](README.ja.md) · [Immutive guides](https://immutive.github.io/Immutive/)

**Edit a factory setting in a tree or table and see why its daily output changes.** This standalone Blazor WebAssembly example uses synthetic data and an educational steady-state calculation. Settings and files are processed in your browser; no account or application server is required.

## Try the example

Open [Factory Simulator](https://immutive.github.io/Immutive/examples/factory-simulator/?lang=en). The initial line runs for 480 net minutes, with filling at 100 units/min and packaging at 110. **Overview** shows 48,000 units/day, with filling as the bottleneck.

1. In **Tree**, open the filling machine's product A speed and change 100 to 120. **Rates** shows the same value. Output becomes **52,800 units/day**, and packaging becomes the bottleneck. **Report** shows one setting change and an increase of 4,800 units, or 10%.
2. Sort **Rates** and enter 0 for that same speed. The error belongs to the stable row ID. The value remains in the editor, while the last valid result, 52,800, is marked as held. Correct the speed to resume calculation.
3. Apply a valid field or subtree while another field has an invalid input. Only the selected changes enter the committed settings. Other pending inputs remain. Use **Apply branch** on the parent line to commit step order. **Apply all** writes nothing while errors remain.
4. In **Products**, rename a product code together with its line and rate references. Undo and Redo restore the complete operation. **Schedule** edits shifts and breaks. Switching Japanese/English preserves values, input text and history.

The editor keeps separate **working input**, **last valid preview**, **committed settings**, and **comparison baseline**. Applying settings does not silently replace the baseline. Select a new baseline explicitly. **Report** compares that baseline with the valid preview, including setting paths, stable IDs, additions, removals, moves, units and both results. Print the report or save it as PDF through the browser.

JSON export contains **committed settings**. Import requires no pending edits and rejects a stale read if the editor changes while reading a file. Invalid files leave the editor untouched. Undo/Redo covers 80 operations across all tabs. Everything is held in this tab's memory: export before reloading or closing it.

## Calculation and limits

- Effective machine capacity is speed × uptime / 100. Parallel capacities add within a step; each serial line uses its minimum step capacity. Every tied minimum is a bottleneck. Daily output sums the lines' capacities × net minutes.
- Net minutes are shift durations minus breaks. Times are integer minutes since midnight, 0–1440. Shifts cannot overlap; breaks must fit inside their parent shift and cannot overlap each other. Adjacent intervals and a fully paused shift are allowed.
- Energy is the sum of machine kW × uptime / 100 × net minutes / 60. Spare capacity still consumes operating power. Unit electricity cost is energy × JPY/kWh ÷ output. Zero output gives an undefined unit cost; a zero comparison baseline gives an undefined percentage.
- Calculations use `decimal` without rounding intermediate values to the display. The report displays up to six decimal places. This is a continuous-flow estimate: it does not round production down to whole units or model materials, changeovers, queues, startup energy or random failures.
- Speed must be positive; power and electricity price may be zero. Their maximum is 1,000,000. Uptime is 0–100%. Decimal inputs allow four fractional digits. IDs are unique within each table and range from 1 to 1,000,000,000. Product codes are case-sensitive, 1–24 UTF-16 code units; names are 1–80. Outer whitespace, control characters and invalid UTF-16 are rejected. Names may repeat.
- Maximum rows: 64 lines, 256 steps, 1,024 machines, 4,096 rates, 128 products, 32 shifts and 256 breaks. Each line needs a step, each step a machine, and every machine a rate for its line's selected product. A machine/product pair has one rate.
- JSON uses `{"version":1,"settings":{...}}`, has a 2 MiB UTF-8 limit and rejects missing, null, duplicate or unknown members, unknown versions and invalid settings. Order is preserved; sorting a displayed table does not change stored step order.

## Run locally

Install .NET SDK 11.0.101, check out the full repository, and run from this directory. The example targets .NET 10 and builds the four libraries from source.

```sh
dotnet publish Browser/FactorySimulator.Browser.csproj -c Release -o Browser/bin/site
python3 -m http.server 5132 --bind 127.0.0.1 --directory Browser/bin/site/wwwroot
```

Open [the local app](http://127.0.0.1:5132/?lang=en). The static HTTP server only serves the published files; calculations and edits run in WebAssembly.

## Verify and read the implementation

```sh
dotnet run --project Checks/FactorySimulator.Checks.csproj -c Release
```

The checks exercise the hand-calculated production examples, validation boundaries, immutable model conversion, JSON rejection, partial apply, conflicts and history. For site assembly and the Japanese/English Chromium checks at 390, 768, 1280 and 1920 px, follow the [portal verification instructions](../../portal/README.md). Scope, evidence and remaining work are tracked in [#164](https://github.com/Immutive/Immutive/issues/164).

[Model.cs](Model.cs) uses Immutability to check immutable records, ValueCollections for ordered hierarchies and product dictionaries, and an Invariants factory for the parent calendar constraint. StructuralView generates the editable flat rows and compares snapshots. [Editor.cs](Editor.cs) shares one edit session across tabs and preserves partial input through application and history. [Calculation.cs](Calculation.cs) always recalculates the complete valid configuration. [Documents.cs](Documents.cs) handles strict JSON. No dependency-inference or incremental-calculation guarantee is claimed.

See [Editing a dictionary through stable rows](Checks/README.md) for an executable comparison of the factory with a rate card whose sites use different key comparers.
