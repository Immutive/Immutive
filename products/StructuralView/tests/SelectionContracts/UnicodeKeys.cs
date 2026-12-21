using Immutive.StructuralView;

namespace SavedKeys;

[GenerateStructureSchema("stock")]
internal sealed record Stock(Dictionary<string, int> Prices);

internal static class UnicodeKeys
{
    internal static void Check()
    {
        foreach (var schema in new[] { Stock.StructureSchema, StructureSchema.From<Stock>("stock") })
        {
            var prices = schema.GetRepeat<int>(nameof(Stock.Prices));
            var amount = prices.Element.GetField<int>();
            // 見た目の同じ文字列でも、辞書が区別するキーを正規化しない。
            // Preserve visually identical strings when the dictionary treats them as distinct keys.
            var stock = new Stock(new(StringComparer.Ordinal)
            {
                ["e\u0301\U0001F642\uFFFD\0"] = 7,
                ["\u00E9\U0001F642\uFFFD\0"] = 8,
                ["\uFFFD"] = 9, [""] = 10, [" "] = 11
            });
            foreach (var (key, price) in stock.Prices)
            {
                var selected = schema.Select(prices.ByKey(key).Get(amount));
                foreach (var restored in new[] { schema.RestoreSelection(selected.SaveSelection()),
                    schema.RestoreSelectionParts(selected.ExportSelection()) })
                    if (!Equals(restored.Read(stock).Values.Single().Value, price))
                        throw new InvalidOperationException("保存したキーの文字が変化しました。");
            }

            // 孤立サロゲートを U+FFFD に置換して別の価格を選ばない。
            // Replacing an unpaired surrogate with U+FFFD could select a different price.
            foreach (var key in new[] { "\uD800", "\uDC00", "a\uD800b", "\uDC00\uD800" })
            {
                var special = new Stock(new(StringComparer.Ordinal) { [key] = 7, ["\uFFFD"] = 8 });
                var selected = schema.Select(prices.ByKey(key).Get(amount));
                if (selected.Read(special).Values.Single().Value is not 7)
                    throw new InvalidOperationException("メモリ上でキーを区別できません。");
                Reject(() => selected.SaveSelection());
                Reject(() => selected.ExportSelection());
            }
        }
    }

    private static void Reject(Action export)
    {
        try { export(); }
        catch (NotSupportedException) { return; }
        throw new InvalidOperationException("不正な Unicode のキーを保存しました。");
    }
}
