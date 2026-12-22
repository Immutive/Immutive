// Input: Units in bin A | 棚 A の在庫数
// Try: Change the stock in bin A. Restore the key, its value and cell [0,1] showing the same stock in a floor plan. | 棚 A の在庫数を変えてください。保存した指定を復元し、棚のキーと値、同じ在庫数を表す配置図の座標 [0,1] を読みます。
using Immutive.StructuralView;

namespace Scenarios.Case19;

[GenerateStructureSchema("stock")]
internal sealed record Stock(Dictionary<string, int> Bins, int[,] Plan);

public static class Example
{
    public static string Run(int input)
    {
        var stock = new Stock(new() { ["A"] = input }, new int[,] { { 0, input }, { 0, 0 } });
        var schema = Stock.StructureSchema;
        var fields = Stock.StructureFields;
        var selected = schema.Select(fields.Bins.Key("A"), fields.Bins.ByKey("A"),
            fields.Plan.Cells.ByCoordinate(0, 1));

        // A key and its dictionary value share a path. IsMapKey distinguishes them.
        // 辞書のキーと値の経路は同じです。IsMapKey で区別します。
        var restored = schema.RestoreSelection(selected.SaveSelection());
        var values = restored.Read(stock).Values.ToArray();
        if (values is not [{ IsMapKey: true, Value: "A" }, { IsMapKey: false, Value: int count },
            { Value: int cell }] || !values[0].Path.Equals(values[1].Path) ||
            values[2].Path[^1].Key is not (IReadOnlyList<int> and [0, 1]) || count != input || cell != count)
            throw new InvalidOperationException("Expected a key, its stock and the matching cell.");

        return $"Bins key → {values[0].Value}\nBins[A] → {count}\nPlan[0,1] → {cell}";
    }
}
