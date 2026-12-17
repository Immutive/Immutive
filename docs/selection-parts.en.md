# Store a selection in database columns

[日本語](selection-parts.md) · [All guides](README.en.md)

Show the second package quantity from shipment 7 and every package quantity from shipment 8. When the user reopens the screen, the same requests should work even if the shipments have changed order.

After `Select`, call `ExportSelection()` to get the selected fields and element selectors as `StructureSelectionParts`. If you prefer a single JSON document, use [`SaveSelection()` and `RestoreSelection(json)`](keys.en.md#restore-a-saved-selection).

## Choose the columns to store

Your application chooses the storage system and table names. If you split a setting across three tables, use the same setting ID in all three.

| Record | Columns | Order |
|---|---|---|
| Setting | `Version`, root `SchemaId` | One record |
| Selected field | Selection index, field `SchemaId` and `FieldId` | Position in `Fields`, starting at zero |
| Selector for one repeat | Selection index, depth, repeat `SchemaId` and `FieldId`, `Kind`, `Repetition`, `KeyPolicyId`, `Index`, key `CodecId`, `Version` and `Payload` | Position in the field's `Elements`, starting at depth zero for the outermost repeat |

Two requests can select the same field on different elements. A field ID alone cannot identify a request. An extension can add a field whose schema ID differs from that of the root or the repeat. For a field outside all repeats, `Elements` is empty.

`Kind` specifies which elements to select. `Repetition` and `KeyPolicyId` describe how to match elements. Store the matching rule even when selecting all elements.

| `StructureSelectionKind` | `Index` | `Key` |
|---|---|---|
| `All` | null | null |
| `ByIndex` | Original zero-based position before selection | null |
| `ByKey` | null | Key codec ID, version and payload. Rectangular array coordinates also use this form. |

Keep `Payload` as a string even for integer keys. Integer `7` and string `"7"` have different `CodecId` values. Preserve whitespace and case. Keep an empty string distinct from null. Restoration rejects integer and coordinate payloads with a trailing NUL, extra leading zeros or a plus sign. In a string key, a NUL is part of the value. An unspecified key policy ID is null. When both IDs are unspecified, the library cannot verify the semantics of the functions on restore.

### Break two requests into four element selectors

Both requests in the following program select the same quantity field. The selection index and depth distinguish the selectors. The table omits shared columns such as field IDs.

| Selection index | Depth | Repeat | `Kind` | `Repetition` | `Index` | Key (codec ID, version, payload) |
|---|---|---|---|---|---|---|
| 0 | 0 | Shipments | `ByKey` | `KeyedSequence` | null | `int32`, 1, `"7"` |
| 0 | 1 | Quantities | `ByIndex` | `Sequence` | 1 | null |
| 1 | 0 | Shipments | `ByKey` | `KeyedSequence` | null | `int32`, 1, `"8"` |
| 1 | 1 | Quantities | `All` | `Sequence` | null | null |

The key follows the shipment when shipments change order. If the packages *within* shipment 7 move, the selection reads the second package in the new order.

## Save and reopen a setting

Replace `Program.cs` in a [new app](package-usage.en.md) with the following code. Two arrays stand in for the field and selector tables. Store the format version and root ID alongside them in a real database. When reading, check for gaps and duplicates in selection indices and depths, and reject selectors with no corresponding field. A database constraint can require all three key columns to have values or all three to be null.

```csharp
using System.Collections.Immutable;
using Immutive.StructuralView;

var schema = Dispatch.StructureSchema;
var shipments = Dispatch.StructureFields.Shipments;
var selected = schema.Select(
    shipments.ByKey(7).Quantities.ByIndex(1),
    shipments.ByKey(8).Quantities.All());

var saved = selected.ExportSelection();
var items = saved.Fields.Select((f, number) =>
    new Item(number, f.SchemaId, f.FieldId)).ToArray();
var elements = saved.Fields.SelectMany((f, number) =>
    f.Elements.Select((e, depth) => new Element(number, depth, e.SchemaId,
        e.FieldId, e.Kind, e.Repetition, e.KeyPolicyId, e.Index,
        e.Key?.CodecId, e.Key?.Version, e.Key?.Payload))).ToArray();

// 設定一件分のデータを読み戻し、選択番号と深さの順で組み立てる。
// Rebuild one setting in selection order, from the outermost repeat inward.
var fields = items.OrderBy(i => i.Number).Select(i =>
    new StructureSelectionField(i.SchemaId, i.FieldId,
        elements.Where(e => e.Number == i.Number)
            .OrderBy(e => e.Depth).Select(e => e.ToSelector()).ToArray()));
var loaded = new StructureSelectionParts(saved.Version, saved.SchemaId, fields.ToArray());
var restored = schema.RestoreSelectionParts(loaded);

// 出荷の並びが変わっても、選択順に 4、10、20 を取得する。
// Even after shipments move, the requests still yield 4, 10 and 20 in that order.
var input = new Dispatch([new(8, [10, 20]), new(7, [3, 4])]);
foreach (var value in restored.Read(input).Values)
    Console.WriteLine($"指定 {value.SelectionIndex} の数量は {value.Value}");

[GenerateStructureSchema("dispatch")]
internal sealed record Dispatch(ImmutableList<Shipment> Shipments);
internal sealed record Shipment([property: StructureSchemaKey] int Id, ImmutableList<int> Quantities);
internal sealed record Item(int Number, string SchemaId, string FieldId);
internal sealed record Element(int Number, int Depth, string SchemaId,
    string FieldId, StructureSelectionKind Kind, StructureRepeatKind Repetition,
    string? KeyPolicyId, int? Index, string? CodecId, int? KeyVersion, string? Payload)
{
    public StructureSelectionElement ToSelector() =>
        new(SchemaId, FieldId, Kind, Repetition, KeyPolicyId, Index,
            (CodecId, KeyVersion, Payload) switch
            {
                (null, null, null) => null,
                ({ } id, int version, { } payload) => new(id, version, payload),
                _ => throw new InvalidDataException("キーの保存列が一部欠けています。")
            });
}
```

The program prints each request's index and quantity. Request 0 returns 4. Request 1 returns both 10 and 20.

```text
指定 0 の数量は 4
指定 1 の数量は 10
指定 1 の数量は 20
```

For handling several values with the same `SelectionIndex`, see [grouping results by request](keys.en.md#map-results-back-to-screen-rows).

`StructureSelectionParts` and `StructureSelectionField` copy the lists passed to them. Reusing your database reader's arrays leaves the constructed setting intact. Keep the shipments and package quantities immutable too. Pass a new input when they change.

## Handle invalid settings

Call `ExportSelection()` on the result of `Select` and `RestoreSelectionParts` on the schema before selection. Reversing the roles raises `InvalidOperationException`. `RestoreSelectionParts` accepts format 2. Before reading input, it verifies the format version, root ID, fields, order of repeats, selectors, matching rules, key types and codec versions. Saving a predicate such as `Where` or `WhereDisplayValue`, a key without a standard codec or a null key throws `NotSupportedException`.

If any request fails to restore, `StructureSelectionRestoreException.Errors` reports the first error for each invalid request in saved order. `SelectionIndex` identifies the original request. It is null for errors affecting the entire setting. Preserve the original, correct the affected requests and restore the whole selection again. If two keys only turn out to be equal under the input dictionary's comparer, the library detects the duplicate when reading the input.

To migrate saved JSON, call `schema.RestoreSelection(json).ExportSelection()` on the current definition. Format 1 selections containing `ByKey` or `All` require reselection because the original matching rules cannot be verified. If units or price calculations might have changed, [compare the definitions](restart.en.md) too.

## Verify the round trip

The [persistence tests](../tests/SelectionContracts/SelectionParts.cs) cover reversed storage order, repeated requests for the same field, dictionary keys, rectangular array coordinates, changes to matching rules and reporting errors together. The [benchmarks](../benchmarks/StructuralView.Benchmarks/Restore.cs) measure elapsed time and allocations for `export-parts` and `restore-parts` with 1, 16 and 128 requests. They exclude database I/O.

```sh
dotnet run --project tests/SelectionContracts -c Release -f net10.0
dotnet run --project benchmarks/StructuralView.Benchmarks -c Release -- --restore
```
