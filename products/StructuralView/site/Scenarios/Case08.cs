// Input: Quantity on line 7 | 明細 7 の数量
// Try: Read the unit price, quantity and subtotal for line 7. The first line has a different ID. | 明細 7 の単価・数量・小計を読みます。先頭の明細は別の ID です。
using Immutive.StructuralView;

namespace Scenarios.Case08;

[GenerateStructureSchema("order")]
internal sealed record Order(Line[] Lines);

internal sealed record Line([property: StructureSchemaKey] int Id, int UnitPrice, int Quantity)
{
    public int Subtotal => UnitPrice * Quantity;
}

public static class Example
{
    public static string Run(int input)
    {
        var order = new Order([new(8, 90, 1), new(7, 25, input)]);
        var row = Order.StructureFields.Lines.ByKey(7);
        var selected = Order.StructureSchema.Select(row.UnitPrice, row.Quantity, row.Subtotal);

        // A single snapshot is enough to get all three values in the requested order.
        // 一つの注文から指定した順に三つの値を取得する。
        var values = selected.Read(order).Values.ToArray();
        if (values.Length != 3 || values.Any(v => v.Path[1].Key is not 7) || !Equals(values[2].Value, 25 * input))
            throw new InvalidOperationException("Expected the subtotal of line 7.");
        return string.Join("   ", values.Select(v => $"{v.Path.LastSegment!.MemberId} = {v.Value}"));
    }
}
