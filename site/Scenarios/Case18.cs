// Input: Whole price to find | 検索する整数の価格
// Try: Search for this price and compare it with prices 0.4 below and above it. Rounding makes all three look alike. | 指定した価格と前後 0.4 の価格を検索します。整数に丸めた表示で検索すると、3 件とも一致します。
using System.Globalization;
using Immutive.StructuralView;

namespace Scenarios.Case18;

[GenerateStructureSchema("prices")]
internal sealed record PriceList(decimal[] Prices);

public static class Example
{
    public static string Run(int input)
    {
        var list = new PriceList([input - 0.4m, input, input + 0.4m]);
        var schema = PriceList.StructureSchema;
        var prices = PriceList.StructureFields.Prices;
        var style = new StructureStyle { NumberFormat = "0", Culture = CultureInfo.InvariantCulture };
        var target = input.ToString(style.Culture);

        // A display filter compares the formatted string but returns the original values.
        // 表示文字列で条件を判定した後も、結果には元の値が残ります。
        var exact = schema.Select(prices.Where(price => price == input));
        var rounded = schema.Select(prices.WhereDisplayValue(style, text => text == target));
        var raw = exact.Read(list).Values.Select(v => (decimal)v.Value!).ToArray();
        var shown = rounded.Read(list).Values.Select(v => (decimal)v.Value!).ToArray();
        if (!raw.SequenceEqual([input]) || !shown.SequenceEqual(list.Prices))
            throw new InvalidOperationException("Expected one exact and three displayed matches.");

        return $"Where → {raw.Single()}\nWhereDisplayValue(\"{target}\") → {string.Join(", ", shown)}";
    }
}
