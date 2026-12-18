# Store a selection in database columns

[日本語](selection-parts.ja.md) · [All guides](README.md)

Store each part of a selection in a column when you need to query the settings. Keep the request number and the depth of each selector so you can rebuild the selection even if the database returns records in a different order.

[Try example 24](https://immutive.github.io/StructuralView/playground/?case=24). The shipment key follows shipment 7 when the list changes order. The box index always picks the second box in the current order.

<a id="break-two-requests-into-four-element-selectors"></a>

## Split nested element selectors by level

Each shipment contains quantities for its boxes. Read the second box of shipment 7 and all boxes of shipment 100. The request number (`SelectionIndex`) distinguishes the two requests.

| `SelectionIndex` | Depth 0 · Shipment | Depth 1 · Quantity | Result |
|---|---|---|---|
| 0 | `ByKey(7)` | `ByIndex(1)` | 14 |
| 1 | `ByKey(100)` | `All()` | 10, 20 |

Both requests select the same field. Keep the [request number](keys.md#map-results-back-to-screen-rows) to group the results. For a single JSON document, see [save and restore](keys.md#restore-a-saved-selection).

## Choose the columns to store

Call `ExportSelection()` after `Select`. Give these records the same setting ID. Your application chooses the table names.

| Record | Columns | Order |
|---|---|---|
| Setting | `Version`, root `SchemaId`. The example also stores the field count to detect a missing last request. | One record |
| Selected field | Selection index, field `SchemaId` and `FieldId` | Position in `Fields`, starting at zero |
| Selector for one repeat | Selection index, depth, repeat `SchemaId` and `FieldId`, `Kind`, `Repetition`, `KeyPolicyId`, `Index`, key `CodecId`, `Version` and `Payload` | Position in `Elements`, starting at zero for the outermost repeat |

An extension may give a field its own schema ID. A field outside all repeats has no selectors. Keep `Repetition` and `KeyPolicyId` even for `All`. If the policy ID is null in both definitions, the library cannot verify the function's meaning.

| `Kind` | `Index` | `Key` |
|---|---|---|
| `All` | null | null |
| `ByIndex` | Original zero-based position | null |
| `ByKey` | null | All three key columns. For shipment 7, `int32`, 1, `"7"`. Coordinates use this form too. |

Preserve `Payload` exactly. Integer `7` and string `"7"` use different codecs. Empty text, null and whitespace are distinct. A NUL belongs to a string key. For integers and coordinates the decoder rejects a trailing NUL, redundant leading zeros or a plus sign.

## Save and reopen a setting

[Create a console app and add the package](quick-start.md#add-the-package). Replace `Program.cs` with the following file and run `dotnet run` in the project directory. It restores two requests for the same field. The first returns 14 and the second returns 10 and 20. [The complete column adapter](../site/Scenarios/Case24.cs) also splits and checks each key.

```csharp
using System.Collections.Immutable;
using Immutive.StructuralView;

var schema = Dispatch.StructureSchema;
var shipments = Dispatch.StructureFields.Shipments;
var saved = schema.Select(
    shipments.ByKey(7).Quantities.ByIndex(1),
    shipments.ByKey(100).Quantities.All()).ExportSelection();

// Keep the selector columns together as a typed record. Both queries return reversed data.
// 要素指定の列を型付きレコードにまとめます。二つの結果はどちらも逆順です。
var items = saved.Fields.Select((f, n) => (n, f.SchemaId, f.FieldId)).Reverse();
var steps = saved.Fields.SelectMany((f, n) =>
    f.Elements.Select((step, depth) => (n, depth, step))).Reverse();

var ordered = items.OrderBy(f => f.n).ToArray();
var levels = steps.OrderBy(s => s.depth).ToLookup(s => s.n);
if (ordered.Length != saved.Fields.Count || ordered.Where((f, n) => f.n != n).Any() ||
    levels.Any(g => g.Key < 0 || g.Key >= ordered.Length || g.Where((s, d) => s.depth != d).Any()))
    throw new InvalidDataException("Check request numbers and depths.");

var fields = ordered.Select(f => new StructureSelectionField(f.SchemaId, f.FieldId,
    levels[f.n].Select(s => s.step).ToArray())).ToArray();
var restored = schema.RestoreSelectionParts(new(saved.Version, saved.SchemaId, fields));

var input = new Dispatch([new(100, [10, 20]), new(7, [3, 14])]);
foreach (var value in restored.Read(input).Values)
    Console.WriteLine($"{value.SelectionIndex} → {value.Value}");

[GenerateStructureSchema("dispatch")]
internal sealed record Dispatch(ImmutableList<Shipment> Shipments);
internal sealed record Shipment([property: StructureSchemaKey] int Id, ImmutableList<int> Quantities);
```

```text
0 → 14
1 → 10
1 → 20
```

`StructureSelectionParts` and `StructureSelectionField` copy the supplied lists. Keep the input immutable too. Pass a new snapshot when it changes.

## Handle invalid settings

| Check | What to do |
|---|---|
| Reading the columns | Check the count, duplicate or missing indices and depths, and selectors without a field. Require all three key columns or none. Correct the data before assigning selection indices. |
| Matching the schema | Call `RestoreSelectionParts` on the original schema. Format 2 checks the root, fields, repeat order, selectors, matching rules and key types and versions before reading input. |
| Reporting errors | `StructureSelectionRestoreException.Errors` returns the first problem for each failed request in saved order. An error for the entire setting has a null `SelectionIndex`. Keep the original, correct the affected requests and retry the whole setting. |
| Reading input | Only the input dictionary's comparer may reveal duplicate keys. |

Reversing the roles of the selected and original schemas raises `InvalidOperationException`. Saving `Where`, `WhereDisplayValue`, a null key or a key without a standard codec raises `NotSupportedException`.

To migrate JSON, use `schema.RestoreSelection(json).ExportSelection()`. Reselect format 1 `ByKey` and `All` requests because their matching rules are unknown. [Compare definitions](restart.md) if units or calculations may differ.

## Verify the round trip

Run the [column checks](../tests/SelectionContracts/SelectionColumns.cs) and [persistence tests](../tests/SelectionContracts/SelectionParts.cs) below. The [benchmarks](../benchmarks/StructuralView.Benchmarks/Restore.cs) measure `export-parts` and `restore-parts` time and allocations for 1, 16 and 128 requests, excluding database I/O.

```sh
dotnet run --project tests/SelectionContracts -c Release -f net10.0
dotnet run --project benchmarks/StructuralView.Benchmarks -c Release -- --restore
```
