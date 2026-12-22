// Input: Number of parts | 部品数
// Try: Parts and labor both use ID 7. Request three prices and count how often the pricing model runs. | 部品と作業で同じ ID 7 を使います。金額 3 項目を求め、計算モデルの実行回数を確かめます。
using Immutive.StructuralView;

namespace Scenarios.Case14;

[GenerateStructureSchema("estimate")]
internal sealed record Estimate(Charge[] Parts, Charge[] Labor);
internal sealed record Charge([property: StructureSchemaKey] int Id, int Quantity, int UnitPrice);

[GenerateStructureSchema("prices")]
internal sealed record Prices(int Subtotal, int Total);

public static class Example
{
    public static string Run(int input)
    {
        int calls = 0;
        Prices Calculate(Charge row)
        {
            // Count calls for the demo. Both fields use the same subtotal.
            // 動作確認のため回数を数える。二つの金額は小計を共有する。
            calls++;
            int subtotal = row.Quantity * row.UnitPrice;
            return new Prices(subtotal, subtotal + subtotal / 10);
        }

        var estimate = Estimate.StructureSchema.ExtendAll<Charge, Prices>(Prices.StructureSchema, Calculate, out var prices);
        var subtotal = prices.Get(Prices.StructureFields.Subtotal);
        var total = prices.Get(Prices.StructureFields.Total);
        var part = Estimate.StructureFields.Parts.ByKey(7);
        var labor = Estimate.StructureFields.Labor.ByKey(7);
        var selected = estimate.Select(part.Get(subtotal), part.Get(total), labor.Get(total));

        var data = new Estimate([new(7, input, 100)], [new(7, 1, 500)]);
        var amounts = selected.Read(data).Values.Select(v => (int)v.Value!).ToArray();
        if (calls != 2 || !amounts.SequenceEqual([100 * input, 110 * input, 550]))
            throw new InvalidOperationException("Expected one calculation per selected line.");
        return $"Parts = {amounts[0]} → {amounts[1]}   Labor = {amounts[2]}   Calculations = {calls}";
    }
}
