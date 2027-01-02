# Keep editing the same row when its code changes

[日本語](README.ja.md) · [Factory walkthrough](../README.md)

**Give each row a stable ID so edits and undo operations still target the same row when a dictionary key changes.** In the factory, renaming product A to B updates the references for filling and packaging. The machine IDs, speeds and saved order stay the same.

## Changing only the letter case

In the [site rate card](RateCard.cs), North ignores case and South distinguishes it. Both sites have rows 7 and 8 with amounts of 10. Start by editing only row 7 in North.

1. Rename `BASE` to `base` in North. The saved key keeps the new spelling. Row 7 in South still reads `BASE`.
2. Set row 8 in North to `base` as well. Building fails on the duplicate even though the amounts are equal. The input remains available and the original is intact. South can store both `BASE` and `base`.
3. Removing a row prevents writing through its old field. Give the replacement a fresh ID when adding the same code again.

## Mapping and validation

The [factory](../Model.cs) edits rates across machines, so a flat row carries the stable ID, machine ID, product code and speed. The [rate card](RateCard.cs) resolves child IDs within each site. Both keep explicit order. Dictionary enumeration order and matching amounts cannot identify the row to edit.

- `ToRows` rejects missing, duplicate and unknown IDs in the order. The rate card excludes key and value comparers from editable fields. Its `[StructureFactory]` takes them from the original site.
- The rate card isolates construction from live validation. `TryBuild` checks both site and overall limits. Only successful builds go through `ToCard` to reconstruct dictionaries. Raising North by one and reducing South by one in a batch keeps the total at 40. One undo restores both sites.
- A charge of 10 fills a budget of 10. Even another `1e-28m` must fail in either row order. Subtracting it directly from 10 with `decimal` rounds the remainder back to 10. The rate card tracks whole units and fractions separately. Charges of 9.9 and 0.1 still fit exactly.
- The rate card handles typed values. In the factory, [Editor.cs](../Editor.cs) keeps unparseable numbers as text across partial commits on other machines. Comparer instances survive in memory only.

## When the number of fractional digits matters

[The speed check](SpeedCheck.cs) starts with a filling rate of 100. The factory compares speeds by numeric value. Entering `100.00` keeps the same speed, so the typed draft has no change or undo entry and no save is needed. The editor keeps typed text in its own history. Changing the speed to `105.00` creates a change and JSON preserves the two fractional digits.

If the digits are part of the data, use `WithComparer` on the speed field to compare both the value and `decimal.Scale`. Call `BeginEdit` and `Compare` on that same schema. Now `100.00` creates an undo entry and survives the JSON round trip. Using the default comparison to decide whether to save would miss this change.

## Run the checks

Use the SDK in the [setup instructions](../README.md) and run this from `examples/FactorySimulator`.

```sh
dotnet run --project Checks -c Release
```

The factory and speed checks run first, followed by rate card round trips, comparers, parent constraints, cancellation, undo and redo. The rate card checks compare each decision against a sum of integer coefficients at a common scale. The rate card runs only in the check project and stays out of the browser download.

<details>
<summary>Repeat the amount and round-trip checks with four released products</summary>

Create a separate .NET 10 console project with nullable references and implicit usings enabled. Copy [Model.cs](../Model.cs), [Documents.cs](../Documents.cs), [SpeedCheck.cs](SpeedCheck.cs) and [RateCard.cs](RateCard.cs) into it. Reference these six packages from the linked GitHub Releases using a local package source.

- [StructuralView 1.1.0](https://github.com/Immutive/Immutive/releases/tag/structuralview/v1.1.0) — `Immutive.StructuralView`, `Immutive.StructuralView.Validation`, `Immutive.StructuralView.Editing`
- [Immutive.Invariants 1.8.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.8.0), [Immutive.Immutability 1.1.0](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.1.0), [Immutive.ValueCollections 1.1.3](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.1.3)

To repeat with StructuralView 1.2.0, switch all three StructuralView packages together and keep the other versions fixed. Replace `Program.cs` with the following and run `dotnet run -c Release`. The checks cover both speed comparisons and the rate card limits.

```cs
FactorySimulator.SpeedCheck.Run();
RateCardExample.RateCardCheck.Run();
```

</details>

## Generator coverage

[The generator checks in #166](https://github.com/Immutive/Immutive/issues/166) compared reading and editing on the same models. `Rate` holds a speed and `Row` has a stable ID. These results apply to the generator tested.

| Property type | Read | Edit |
|---|---|---|
| `IReadOnlyDictionary<string, decimal>`, `IReadOnlyDictionary<string, Rate>` | Pass | SVGEN002 |
| `ValueDictionary<string, decimal>`, `ValueArray<Row>` | Pass | SVGEN002 |
| `IReadOnlyList<IReadOnlyList<int>>`, `ImmutableArray<ImmutableArray<int>>` | Pass | SVGEN002 |
| Named rows with stable keys at both parent and child levels | Pass | Pass |

Mapping to keyed rows lets the application choose comparers, when to reject duplicates, how to assign replacement IDs and how to maintain order. Reconsider a direct dictionary editor if it preserves those choices and reduces mapping and validation code in multiple applications.
