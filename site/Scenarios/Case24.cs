// Input: Shipment ID | 出荷 ID
// Try: Pick a shipment and read the second box. Restore the shipment key and box index from columns returned in reverse order. | 出荷 ID を指定して 2 箱目の数量を読みます。保存した列を逆順に受け取っても、出荷キーと箱の位置を復元できます。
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
        var parts = selection.ExportSelection();

        // Store the request number and nesting depth separately, as in two database tables.
        // データベースの 2 表を想定し、選択番号と入れ子の深さを分けて保存します。
        var fields = parts.Fields.Select((f, number) => new { number, f.SchemaId, f.FieldId }).Reverse().ToArray();
        var steps = parts.Fields.SelectMany((f, number) => f.Elements.Select((e, depth) => new
        {
            number, depth, e.SchemaId, e.FieldId, e.Kind, e.Repetition, e.KeyPolicyId, e.Index,
            Codec = e.Key?.CodecId, Version = e.Key?.Version, Payload = e.Key?.Payload
        })).Reverse().ToArray();

        var loaded = fields.OrderBy(f => f.number).Select(f => new StructureSelectionField(
            f.SchemaId, f.FieldId, steps.Where(s => s.number == f.number).OrderBy(s => s.depth)
                .Select(s => new StructureSelectionElement(s.SchemaId, s.FieldId, s.Kind, s.Repetition,
                    s.KeyPolicyId, s.Index, (s.Codec, s.Version, s.Payload) switch
                    {
                        (null, null, null) => null,
                        ({ } codec, int version, { } payload) => new(codec, version, payload),
                        _ => throw new InvalidDataException("Incomplete key columns.")
                    })).ToArray())).ToArray();

        // Restoration checks each step against the current matching rules.
        // 復元時に各階層の照合規則が現在の定義と一致するか検査します。
        var restored = schema.RestoreSelectionParts(new(parts.Version, parts.SchemaId, loaded));
        var dispatch = new Dispatch([new(100, [10, 20]), new(input, [0, input * 2])]);
        var values = restored.Read(dispatch).Values.ToArray();
        if (values is not [{ SelectionIndex: 0, Value: int quantity },
            { SelectionIndex: 1, Value: 10 }, { SelectionIndex: 1, Value: 20 }] || quantity != input * 2)
            throw new InvalidOperationException("Unexpected shipment or box order.");

        return $"ByKey({input}) → ByIndex(1) → {quantity}\nByKey(100) → All → {values[1].Value}, {values[2].Value}";
    }
}
