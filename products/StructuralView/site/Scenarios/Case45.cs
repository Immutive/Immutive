// Input: New amount on line 1 | 明細 1 の変更後の金額
// Try: Show this amount only on the right and hide line 2's amount on both sides. Compare these cells with a missing line, null and an empty string. | 明細 1 の金額は右だけに表示し、明細 2 の金額は両側で隠します。明細の欠損、null、空文字列との違いを確認します。
using Immutive.StructuralView;

namespace Scenarios.Case45;

[GenerateStructureSchema("order")]
internal sealed record Order(Line[] Lines);
internal sealed record Line([property: StructureSchemaKey, StructureSchemaIgnore] int Id, int Amount, string? Note);

public static class Example
{
    public static string Run(int input)
    {
        var before = new Order([new(1, 100, null), new(2, 30, "ok"), new(3, 40, "end")]);
        var after = new Order([new(1, input, ""), new(2, 30, "ok")]);
        var comparison = Order.StructureSchema.Compare(before, after);

        static StructurePath Amount(int id) => StructurePath.Root
            .AppendMember(nameof(Order.Lines)).AppendKey(id).AppendMember(nameof(Line.Amount));
        var style = new StructureStyle
        {
            DifferencesOnly = false,
            Layout = new StructureLayout.Flat(StructureTableShape.Wide)
            {
                InlineValues = true, ChangedSubtreeDepth = null
            }
        };
        var left = style with { HiddenPaths = [Amount(1), Amount(2)] };
        var right = style with { HiddenPaths = [Amount(2)] };
        return comparison.ForDisplay(left, right).RenderMarkdown();
    }
}
