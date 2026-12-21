// Input: Confirmed quantity | 確定した数量
// Try: Give line 7 a quantity, then compare it with a null quantity, a null list and an empty list. | 明細 7 に数量を設定し、数量が null、一覧が null、一覧が空の場合と比べてください。
using Immutive.StructuralView;

namespace Scenarios.Case20;

[GenerateStructureSchema("orders")]
internal sealed record Order(Line[]? Lines);
internal sealed record Line([property: StructureSchemaKey] int Id, int? Quantity);

public static class Example
{
    public static string Run(int input)
    {
        var quantity = Order.StructureFields.Lines.ByKey(7).Quantity;
        var selected = Order.StructureSchema.Select(quantity);

        // Present means the field was reached, even when its value is null.
        // 数量の項目まで到達すれば、値が null でも Present です。
        StructureValue Read(Line[]? lines) => selected.Read(new Order(lines)).Values.Single();
        var confirmed = Read([new(7, input)]);
        var pending = Read([new(7, null)]);
        var noList = Read(null);
        var empty = Read([]);

        if (!Equals(confirmed.Value, input) ||
            pending is not { Status: StructureValueStatus.Present, Value: null } ||
            noList.Status != StructureValueStatus.NullAncestor || empty.Status != StructureValueStatus.Missing)
            throw new InvalidOperationException("Expected three distinct ways to have no quantity.");

        return $"Quantity {confirmed.Value} → {confirmed.Status}\nQuantity null → {pending.Status}\n" +
            $"Lines null → {noList.Status}\nLines [] → {empty.Status}";
    }
}
