// Input: Shipment ID | 出荷 ID
// Try: Read the second box. Then check which requests fail when a key version and a key type change. | 2 箱目の数量を読みます。キーの版と型が変わると、どの指定を直す必要があるかも確認します。
using Immutive.StructuralView;

namespace Scenarios.Case24;

[GenerateStructureSchema("dispatch")]
internal sealed record Dispatch(Shipment[] Shipments);
internal sealed record Shipment([property: StructureSchemaKey] int Id, int[] Quantities);

public static class Example
{
    public static string Run(int input)
    {
        var schema = Dispatch.StructureSchema;
        var shipments = Dispatch.StructureFields.Shipments;
        var selection = schema.Select(shipments.ByKey(input).Quantities.ByIndex(1),
            shipments.ByKey(100).Quantities.All());
        var saved = Columns.Split(selection.ExportSelection());
        var restored = schema.RestoreSelectionParts(saved.Join());
        var dispatch = new Dispatch([new(100, [10, 20]), new(input, [0, input * 2])]);
        var values = restored.Read(dispatch).Values.ToArray();
        if (values is not [{ SelectionIndex: 0, Value: int quantity },
            { SelectionIndex: 1, Value: 10 }, { SelectionIndex: 1, Value: 20 }] || quantity != input * 2)
            throw new InvalidOperationException("Unexpected shipment or box order.");

        // Show all affected requests together. Screen numbers start at 1.
        // キーの版と型を変え、直す指定をまとめて画面の番号で示す。
        var broken = saved with { Steps = saved.Steps.Select(s => s.Depth != 0 ? s :
            s.Number == 0 ? s with { Version = 99 } : s with { Codec = "string" }).ToArray() };
        try { schema.RestoreSelectionParts(broken.Join()); }
        catch (StructureSelectionRestoreException e) when (e.Errors is [{ SelectionIndex: 0 }, { SelectionIndex: 1 }])
        {
            var numbers = string.Join(", ", e.Errors.Select(error => $"#{error.SelectionIndex + 1}"));
            return $"ByKey({input}) → ByIndex(1) → {quantity}\nByKey(100) → All → {values[1].Value}, {values[2].Value}\n" +
                $"Invalid key version or type → requests {numbers}";
        }
        throw new InvalidOperationException("Both requests should fail.");
    }
}

internal sealed record Item(int Number, string SchemaId, string FieldId);
internal sealed record Step(int Number, int Depth, string SchemaId, string FieldId, StructureSelectionKind Kind,
    StructureRepeatKind Repetition, string? KeyPolicyId, int? Index, string? Codec, int? Version, string? Payload)
{
    public bool ValidAt(int depth) => Depth == depth &&
        (Codec, Version, Payload) is (null, null, null) or ({ }, int, { });

    public StructureSelectionElement ToSelector() => new(SchemaId, FieldId, Kind, Repetition, KeyPolicyId,
        Index, Codec is null ? null : new(Codec, Version!.Value, Payload!));
}

internal sealed record Columns(int Version, string SchemaId, int Count, Item[] Items, Step[] Steps)
{
    // Simulate two queries that return the stored columns in reverse order.
    // 保存した項目と要素指定を、それぞれ逆順に読み出す。
    public static Columns Split(StructureSelectionParts parts) => new(parts.Version, parts.SchemaId, parts.Fields.Count,
        parts.Fields.Select((f, number) => new Item(number, f.SchemaId, f.FieldId)).Reverse().ToArray(),
        parts.Fields.SelectMany((f, number) => f.Elements.Select((e, depth) =>
            new Step(number, depth, e.SchemaId, e.FieldId, e.Kind, e.Repetition, e.KeyPolicyId, e.Index,
                e.Key?.CodecId, e.Key?.Version, e.Key?.Payload))).Reverse().ToArray());

    public StructureSelectionParts Join()
    {
        // Verify storage order before mapping a saved number to SelectionIndex.
        // 欠番や重複を詰めると SelectionIndex がずれるため、組み立てる前に検査する。
        var items = Items.OrderBy(i => i.Number).ToArray();
        if (Count != items.Length || items.Where((item, number) => item.Number != number).Any())
            throw new InvalidDataException("Check the stored count and selection numbers.");

        var levels = Steps.OrderBy(s => s.Depth).ToLookup(s => s.Number);
        var invalid = levels.Where(g => g.Key < 0 || g.Key >= Count ||
            g.Where((step, depth) => !step.ValidAt(depth)).Any()).Select(g => g.Key).Order().ToArray();
        if (invalid.Length != 0)
            throw new InvalidDataException($"Check steps and key columns for selection indices {string.Join(", ", invalid)}.");

        return new(Version, SchemaId, items.Select(i => new StructureSelectionField(i.SchemaId, i.FieldId,
            levels[i.Number].Select(step => step.ToSelector()).ToArray())).ToArray());
    }
}
