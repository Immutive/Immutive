// Input: New unit price of line 7 | 明細 7 の変更後の単価
// Try: Set the price to 50. Line 7 moved behind line 8. Compare following its ID with reading the first line. | 単価を 50 にしてください。明細 7 が明細 8 の後ろに移ります。ID で追う場合と先頭を読む場合の違いを確認します。
using Immutive.StructuralView;

namespace Scenarios.Case48;

[GenerateStructureSchema("orders")]
internal sealed record Order(Line[] Lines);
internal sealed record Line(int Id, int Price);

public static class Example
{
    public static string Run(int input)
    {
        var before = new Order([new(7, 100), new(8, 20)]);
        var after = new Order([new(8, 20), new(7, input)]);
        var lines = Order.StructureFields.Lines;
        var byPosition = Order.StructureSchema;
        var first = lines.ByIndex(0);
        var atStart = byPosition.Select(first.Id, first.Price);

        // WithKey returns a new schema. Use its repeat to follow an ID through a reorder.
        // WithKey が返す新しいスキーマの繰り返しを使って、並べ替え後も同じ ID を追う。
        var byId = byPosition.WithKey(lines.Source, lines.Id, policyId: "line-id");
        var line7 = byId.GetRepeat(lines.Source).ByKey(7);
        var sameLine = byId.Select(line7.Get(lines.Id), line7.Get(lines.Price));

        string Describe(StructureSchema<Order> selection)
        {
            var comparison = selection.Compare(before, after);
            var left = comparison.Before.Values.ToArray();
            var right = comparison.After.Values.ToArray();
            return $"ID {left[0].Value} → {right[0].Value} · {left[1].Value} → {right[1].Value}";
        }

        return $"ByKey(7) · {Describe(sameLine)}\nByIndex(0) · {Describe(atStart)}";
    }
}
