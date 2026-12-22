// Input: Saved line prices | 保存する単価の件数
// Try: Add price requests after Shipping and Quantity. Remove Shipping and UnitPrice, then see which request numbers fail together. | 送料と数量の後に、指定した件数の単価を追加します。定義から送料と単価を外し、復元できない指定の番号をまとめて確認してください。
using Immutive.StructuralView;

namespace Scenarios.Case25;

[GenerateStructureSchema("orders")]
internal sealed record Order(int Shipping, Line[] Lines);
internal sealed record Line([property: StructureSchemaKey] int Id, int Quantity, int UnitPrice);

public static class Example
{
    public static string Run(int input)
    {
        var schema = Order.StructureSchema;
        var fields = Order.StructureFields;
        var lines = fields.Lines;
        List<StructureSelection<Order>> requests = [fields.Shipping, lines.ByKey(1).Quantity];
        for (int id = 1; id <= input; id++)
            requests.Add(lines.ByKey(id).UnitPrice);
        var saved = schema.Select([.. requests]).SaveSelection();

        var revised = schema.Without(fields.Shipping)
            .Transform(lines.Source, line => line.Without(lines.UnitPrice));
        try { revised.RestoreSelection(saved); }
        catch (StructureSelectionRestoreException error)
        {
            // Convert zero-based positions to the numbers on the settings screen. No order is read.
            // 選択番号を画面上の 1 始まりの番号に直します。注文データの取得は不要です。
            var failed = error.Errors.Select(e => e.SelectionIndex + 1).ToArray();
            if (failed.Length != input + 1 || failed[0] != 1 ||
                failed.Skip(1).Where((number, i) => number != i + 3).Any())
                throw new InvalidOperationException("Only request 2 should still be valid.");

            var prices = input == 1 ? "#3" : $"#3–#{failed[^1]}";
            return $"{failed.Length} errors\n#{failed[0]} Shipping → removed\n" +
                $"#2 Quantity → OK\n{prices} UnitPrice → removed";
        }
        throw new InvalidOperationException("The removed fields should prevent restoration.");
    }
}
