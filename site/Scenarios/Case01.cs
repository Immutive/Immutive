// Input: Units on shelf | 棚の在庫数
// Try: Read cell [0,1], the Express flag and the number of kits you can pack in pairs. | 座標 [0,1] の在庫数、速達指定、2 個ずつで作れるセット数を読み取ります。
using Immutive.StructuralView;

namespace Scenarios.Case01;

[Flags]
internal enum Delivery { Tracked = 1, Express = 2 }

[GenerateStructureSchema("warehouse")]
internal sealed record Warehouse(int[,] Stock, Delivery Options, Part Box);
internal sealed record Part(int Count, Kit? Kit);
internal sealed record Kit(Part Component);

public static class Example
{
    public static string Run(int input)
    {
        // The generated definition can recurse. This input ends at the component.
        // 生成した定義は再帰できる。入力は部品で終わる。
        var box = new Part(1, new Kit(new Part(2, null)));
        var warehouse = new Warehouse(new int[,] { { 0, input } }, Delivery.Tracked | Delivery.Express, box);
        var fields = Warehouse.StructureFields;
        var selected = Warehouse.StructureSchema.Select(
            fields.Stock.Cells.ByCoordinate(0, 1),
            fields.Options.ByKey(Delivery.Express),
            fields.Box.Kit.Component.Count);

        // The generator tests also check the same shapes with Reflection.
        // 生成器のテストでは同じ形状を Reflection でも確認する。
        var values = selected.Read(warehouse).Values.Select(v => v.Value).ToArray();
        if (values is not [int units, Delivery.Express, int perKit] || units != input || perKit != 2)
            throw new InvalidOperationException("Unexpected packing values.");
        return $"Stock[0,1] = {units}   Delivery = {values[1]}   Kits = {units / perKit}";
    }
}
