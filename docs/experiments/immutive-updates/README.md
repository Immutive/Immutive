# Immutive.Updates

[日本語](README.ja.md) · [#289](https://github.com/Immutive/Immutive/issues/289) · [Results in Japanese](INDEX.ja.md)

Edit any subset of declared properties, validate affected ancestors once and apply a batch of changes by row key. Experimental local alpha for .NET 10 and Immutive.Invariants 1.0.0. The generator runs in the .NET 10 SDK compiler.

## Try it

Install Python 3.10+ and .NET SDK 10.0.405 or a later patch in the same feature band. Run these commands here. The first run downloads [Invariants 1.0.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.0.0), verifies its SHA-256 and builds the local package. The name and version are provisional.

```sh
python3 verify.py --fetch
dotnet run --project samples/Orders -c Release
```

For offline use, put the official `Immutive.Invariants.1.0.0.nupkg` in `packages/` and omit `--fetch`. The expected hash is pinned in [verify.py](verify.py).

One rejected line leaves the original order untouched. Correct its quantity and submit again. The example prints `10 Quantity InStock` and `Committed 9 units`.

## Declare the editable properties

Given a validated Line with Quantity.Units and a nullable Note, add a partial struct to the same compilation as the models. See [the complete example](samples/Orders/Program.cs).

```csharp
using Immutive.Updates;

public partial struct LineChanges
{
    [GenerateUpdates]
    public static (int Units, string? Note) Read(Line row)
        => (row.Quantity.Units, row.Note);
}
```

## Apply changes

The following code uses an existing validated line.

```csharp
LineChanges edit = default;
edit.SetUnits(5);
edit.SetNote(null);
if (edit.TryApply(line, out var updated, out var failure))
    line = updated;
```

The default struct leaves every field untouched. Set supplies a value including zero or null, Clear drops an override, Has checks presence and Get reads the override or the original. The generated code calls the existing factories from the changed children to the root. The first failing factory returns all its violations and its relative path. Always pass a non-null validated root.

## Change multiple rows

Given an immutable array of validated lines, keyed by an integer Id, the generator also provides typed extension methods. Bring the namespace containing LineChanges into scope.

```csharp
var edits = new UpdateBatch<int, Line, LineChanges>(row => row.Id);
edits.SetUnits(10, 5);
edits.SetNote(10, null);
edits.SetUnits(20, 3);
var preview = edits.Check(lines);
if (edits.TryApply(lines, out var candidate, out var problems)
    && candidate.Sum(row => row.Quantity.Units) <= 10)
{
    lines = candidate;
    edits.Clear();
}
```

Each setter merges one property for its key. `ClearUnits(10)` drops one override. `Remove(10)` drops a row. `TryGet(key, out var edit)` retrieves a struct copy. Use `Set(key, edit)` to replace the entire patch. `Check` runs the same row checks without copying the array. `TryApply` returns the original array on failure. Both operations preserve the draft. A rejected factory yields Invalid with a relative path and violations. MissingKey, DuplicateKey and KeyChanged identify address errors. Only targeted keys are checked. Key equivalence uses the supplied comparer.

## Reuse positions across drafts

For repeated checks of one order, keep one index and create a new batch per request.

```csharp
var index = new RowIndex<int, Line>(row => row.Id);
var first = index.CreateBatch<LineChanges>();
first.SetUnits(10, 5);
var initialErrors = first.Check(lines);

var second = index.CreateBatch<LineChanges>();
second.SetNote(20, null);
var revisedErrors = second.Check(lines);
index.Clear();
```

The first check records keys and positions for all lines. The second checks only the note on line 20. It reuses the positions without inheriting the changes to line 10. A different backing array triggers a rebuild. Supply the complete current draft on each request.

Keep a separate index per parent and version, with single-threaded access. A batch's `Clear()` discards only its own draft. Use `index.Clear()` or drop the index to release the source array. Only duplicate keys targeted by a draft cause errors. Budget for initial construction and retained memory. The application still checks the version and parent rules.

## Use the package

After verification, both packages are available in `packages/`. With this experiment at `../immutive-updates`, run the following from a separate .NET 10 model project. For later restores, retain this feed in that project's NuGet sources.

```sh
dotnet package add Immutive.Updates --version 0.1.0-alpha.2 --source ../immutive-updates/packages
```

From this directory, `dotnet run --project samples/Planning -c Release -- --urls http://localhost:5104` starts the grid. Open http://localhost:5104. Move one worker between the first two rows. Edit a team limit from any of its rows. Change a finish time beyond closing, then correct closing too. Invalid text remains editable. The server keeps only an in-memory snapshot. A version mismatch rejects stale submissions.

## Contract and limits

- Put one attributed static expression-bodied method in a top-level mutable partial struct. Declare a property chain or a tuple of chains. The return element names control the API. For a single property the method name is used. More than 64 columns use multiple masks. Duplicate and overlapping paths, implicit type changes and nullable intermediate nodes are rejected. A nullable leaf can be replaced or explicitly cleared to null.
- The root and intermediate nodes are sealed models using the same compilation's Invariants factories. Non-null validated values, deterministic rules and immutable row keys are required. Rules depending on the entire collection, the correction targets, parsing and optimistic version checks belong to the application. The sample uses [PlanRules](samples/Planning/Plan.cs) and [GridDraft](samples/Planning/GridDraft.cs). The library does not infer dependencies of arbitrary C#.
- A batch is mutable and single-threaded. Checking the same array with the same targets reuses positions. For a standalone batch, a new target or source requires a scan and Clear releases the referenced source. Successful changes to an ImmutableArray copy its storage once and share untouched objects. No insert, delete, identity change, automatic merge or persistence. On a different version, check for conflicts before reapplying the draft.
- Generator errors UPD001–003 concern the partial struct, method signature and number of declarations. UPD004–005 require supported paths and models. UPD006–008 reject overlapping targets, incompatible types and naming collisions.

## Reproduce

Run `python3 verify.py` with Python 3.10+ and .NET 10 SDK to pack and run isolated consumers, including positive and negative builds. `--no-pack` tests previously built packages. `--jit` adds the disassembly comparison. Optional `python3 tests/grid_ui.py` needs Playwright for Python and Chromium. See the [initial measurements](RESULTS.ja.md) and [index comparison](INDEX.ja.md) for the tested scope.

Append `--RowIndex=true` to the [planning sample](samples/Planning/Program.cs) command to enable one index per team. The default rescans. After verification, run `python3 tests/grid_latency.py` with the same browser dependencies to compare input event to validated DOM status for two teams of 96 jobs each.
