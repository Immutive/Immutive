// Input: Price of the new line | 追加する明細の単価
// Try: Set a price on new line 7. Trace the displayed price to its original value and see why only the line counts as added. | 新しい明細 7 の単価を指定します。画面の単価から元の値に戻り、追加として数えるのが明細 1 件だけである理由を確認してください。
using Immutive.StructuralView;

namespace Scenarios.Case30;

[GenerateStructureSchema("orders")]
internal sealed record Order(Line[] Lines);
internal sealed record Line([property: StructureSchemaKey] int Id, int UnitPrice);

public static class Example
{
    public static string Run(int input)
    {
        var lines = Order.StructureFields.Lines;
        var selected = Order.StructureSchema.Select(lines.All().UnitPrice);
        var comparison = selected.Compare(new Order([]), new Order([new(7, input)]));
        var style = new StructureStyle { PathSeparator = " / " }
            .WithMember(lines.Source, new StructureItemStyle().WithKeyFormat<int>((id, _) => $"#{id}"));

        // The price belongs to the added line. Only the line has a direct change.
        // 単価は追加した明細の一部です。直接の変更は明細にだけあります。
        var screen = comparison.ForDisplay(style);
        var price = screen.After.Values.Single();
        var source = price.GetSourceNode();
        var line = price.RelatedChange?.After;
        if (!Equals(source.Value, input) || price.GetSourcePath() is not [_, { Key: 7 }, _] ||
            price.DirectChange is not null || line?.DirectChange?.Change.Kind != StructureChangeKind.Added ||
            line.DirectChange != price.RelatedChange || screen.ChangeCount != 1)
            throw new InvalidOperationException("A price inside an added line should share the line's change.");

        return $"{price.DisplayPath} → {source.Path} = {source.Value}\n" +
            $"UnitPrice.DirectChange = null\n{line.DisplayPath} → {line.DirectChange.Change.Kind}";
    }
}
