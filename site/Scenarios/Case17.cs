// Input: Unit price of line 7 | 明細 7 の単価
// Try: Set the price of line 7. The two missing prices should stay in their requested positions, before and after it. | 明細 7 の単価を変えてください。指定した順に、前後には欠損した明細 10 と 9 が残ります。
using Immutive.StructuralView;

namespace Scenarios.Case17;

[GenerateStructureSchema("orders")]
internal sealed record Order(Line[] Lines);
internal sealed record Line([property: StructureSchemaKey] int Id, int UnitPrice);

public static class Example
{
    public static string Run(int input)
    {
        var order = new Order([new(7, input), new(8, 25)]);
        var lines = Order.StructureFields.Lines;
        int[] ids = [10, 7, 9];
        var selection = Order.StructureSchema.Select(ids.Select(id => lines.ByKey(id).UnitPrice).ToArray());
        var prices = selection.Read(order).Values.ToArray();

        // Both missing paths end at Lines. SelectionIndex identifies the requested ID.
        // 欠損した 2 件の経路はどちらも Lines で終わります。選択番号で指定した ID に戻れます。
        if (prices is not [{ SelectionIndex: 0, Status: StructureValueStatus.Missing },
            { SelectionIndex: 1, Value: int price }, { SelectionIndex: 2, Status: StructureValueStatus.Missing }]
            || price != input)
            throw new InvalidOperationException("Expected only the second request to match.");

        return string.Join("\n", prices.Select(p =>
            $"#{ids[p.SelectionIndex!.Value]} UnitPrice → {p.Value ?? p.Status}"));
    }
}
