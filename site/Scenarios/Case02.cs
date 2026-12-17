// Input: Units in lot B | ロット B の在庫数
// Try: Follow lot B by code after a move. Supplier notes stay outside the comparison. | ロット B の移動後もコードで在庫数を追います。仕入先のメモは比較から外します。
using Immutive.StructuralView;

namespace Scenarios.Case02;

internal sealed record Stock(Lot[] Lots);
internal sealed record Lot(string Code, int Units, string SupplierNote);

public static class Example
{
    public static string Run(int input)
    {
        // Register just the quantity on this existing type. TypeRules.cs also covers Reflection.
        // 既存の型から数量だけを登録する。TypeRules.cs では Reflection も検査する。
        var lot = StructureSchema.Define<Lot>("lot", b =>
            b.Scalar(nameof(Lot.Units), x => x.Units));
        StructureRepeat<Stock, Lot> lots = null!;
        var stock = StructureSchema.Define<Stock>("stock", b =>
            lots = b.Repeat(nameof(Stock.Lots), x => x.Lots, x => x.Code, lot));
        var units = lot.GetField<int>(nameof(Lot.Units));
        var selected = stock.Select(lots.ByKey("B").Get(units));

        var before = new Stock([new("A", 3, ""), new("B", 0, "pending")]);
        var after = new Stock([new("B", input, "ready"), new("A", 3, "")]);
        var change = selected.Compare(before, after).Changes.Single();
        if (change.Path[1].Key is not "B" || !Equals(change.After?.Value, input))
            throw new InvalidOperationException("The wrong lot changed.");
        return $"{change.Path}   {change.Before!.Value} → {change.After.Value}";
    }
}
