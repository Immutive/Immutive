// Input: Quantity of part 3 | 部品 3 の数量
// Try: Set the quantity of a nested part. Restore its cost after checking a unit price revision from 100 to 120. | 孫部品 3 の数量を変えてください。単価を 100 から 120 に改訂したことを検出し、同じ部品の金額を新しい規則で取得します。
using Immutive.StructuralView;

namespace Scenarios.Case27;

[GenerateStructureSchema("parts")]
internal sealed record Part([property: StructureSchemaKey] int Id, int Quantity, Part[] Children);

public static class Example
{
    private static StructureSchema<Part> Define(int price, string rule, out StructureAddedField<Part, int> cost)
    {
        var parts = Part.StructureSchema;
        return parts.ExtendAll("pricing", "Cost", (Part p) => p.Quantity * price, out cost,
            contract: new(unitId: "JPY", calculationId: rule));
    }

    public static string Run(int input)
    {
        var part = new Part(1, 1, [new(2, 2, [new(3, input, [])])]);
        var original = Define(100, "price/v1", out var cost);
        var third = Part.StructureFields.Children.ByKey(2).Children.ByKey(3);
        var selection = original.Select(third.Get(cost)).SaveSelection();
        var definition = original.ExportStructure(t => t.Name).ToJson();

        // Rebuild the calculation in code. Check its revision before reusing the saved path.
        // 計算はコードで再登録します。改訂内容を確認してから保存した経路を使います。
        var revised = Define(120, "price/v2", out _);
        var saved = StructureDefinitionSnapshot.FromJson(definition);
        var change = saved.Compare(revised.ExportStructure(t => t.Name)).Single();
        if (change is not { FieldId: "Cost", Before.CalculationId: "price/v1", After.CalculationId: "price/v2" })
            throw new InvalidOperationException("Expected a single revision of the cost rule.");

        var before = original.RestoreSelection(selection).Read(part).Values.Single();
        var after = revised.RestoreSelection(selection).Read(part).Values.Single();
        if (!Equals(before.Value, input * 100) || !Equals(after.Value, input * 120))
            throw new InvalidOperationException("The saved path should select part 3 under both rules.");

        return $"{change.Before.CalculationId} → {change.After.CalculationId}\n" +
            $"{after.Path} = {before.Value} → {after.Value} JPY";
    }
}
