// Input: Line ID to save | 保存する明細 ID
// Try: Choose a line ID. Save the price and shipping fields, then try restoring them after the shipping field is removed. | 明細 ID を指定し、単価と送料の選択を保存します。通常の復元結果と、送料の項目を削除した後の結果を比べてください。
using Immutive.StructuralView;

namespace Scenarios.Case23;

[GenerateStructureSchema("orders")]
internal sealed record Order(int Shipping, Line[] Lines);
internal sealed record Line([property: StructureSchemaKey] int Id, int UnitPrice);

public static class Example
{
    public static string Run(int input)
    {
        var schema = Order.StructureSchema;
        var fields = Order.StructureFields;
        var selected = schema.Select(fields.Lines.ByKey(input).UnitPrice, fields.Shipping);
        var saved = selected.SaveSelection();

        // The saved key follows the line even when another line comes first.
        // 先頭に別の明細があっても、保存したキーで対象の明細を追えます。
        var order = new Order(5, [new(100, 1000), new(input, input * 10)]);
        var values = schema.RestoreSelection(saved).Read(order).Values.ToArray();
        if (values.Length != 2 || !Equals(values[0].Path[1].Key, input) ||
            !Equals(values[0].Value, input * 10) || !Equals(values[1].Value, 5))
            throw new InvalidOperationException("Expected the selected unit price followed by shipping.");

        var revised = schema.Without(fields.Shipping);
        try { revised.RestoreSelection(saved); }
        catch (StructureSelectionRestoreException error) when (error.Errors is [{ SelectionIndex: 1 }])
        {
            return $"#{input} UnitPrice → {values[0].Value}\nShipping → {values[1].Value}\n" +
                "Without Shipping → request 2 rejected";
        }
        throw new InvalidOperationException("The saved shipping field no longer exists.");
    }
}
