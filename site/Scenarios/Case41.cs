// Input: Quantity in the second package | 2 箱目の数量
// Try: Inspect the two nested sequence definitions without an order. Read the second quantity in shipment 7 by key and index. | 入力なしで二重の繰り返しの定義をたどります。出荷 7 の 2 箱目の数量をキーと位置で読みます。
using Immutive.StructuralView;

namespace Scenarios.Case41;

[GenerateStructureSchema("dispatch")]
internal sealed record Dispatch(Shipment[] Shipments);
internal sealed record Shipment([property: StructureSchemaKey] int Id, int[] Quantities);

public static class Example
{
    public static string Run(int input)
    {
        var schema = Dispatch.StructureSchema;
        var quantities = schema.GetDescendants().Single(f => f.MemberId == nameof(Shipment.Quantities));
        var element = schema.GetFields(quantities).Single();
        var definition = schema.GetAncestors(element).Reverse().Append(element)
            .Select(field => field.MemberId ?? "[]");

        var quantity = Dispatch.StructureFields.Shipments.ByKey(7).Quantities.ByIndex(1);
        var dispatch = new Dispatch([new(8, []), new(7, [5, input])]);
        var value = schema.Select(quantity).Read(dispatch).Values.Single();
        return $"Definition   {string.Join(" / ", definition)}\nInput   {value.Path} = {value.Value}";
    }
}
