// Input: Line ID to move | 移動する明細 ID
// Try: Move the chosen line behind line 100. Line 0 is excluded, but its original position still counts. | 指定した明細を 100 番の後ろへ移します。0 番を除いても元の位置は保持されます。
using Immutive.StructuralView;

namespace Scenarios.Case09;

[GenerateStructureSchema("queue")]
internal sealed record Queue(Line[] Lines);
internal sealed record Line([property: StructureSchemaKey] int Id, int Units);

public static class Example
{
    public static string Run(int input)
    {
        var before = new Queue([new(0, 0), new(input, 3), new(100, 4)]);
        var after = new Queue([new(0, 0), new(100, 4), new(input, 3)]);
        var lines = Queue.StructureFields.Lines;
        var active = lines.Where(lines.Units, n => n > 0);
        var result = Queue.StructureSchema.Select(active.Units).Compare(before, after);

        // SourceIndex includes the filtered line. BeforeOrder lists only the surviving keys.
        // 元の位置は除外した明細も数える。BeforeOrder には残ったキーだけが並ぶ。
        var display = result.ForDisplay(new StructureStyle { DifferencesOnly = false });
        var first = display.Before.Root!.Children.Single().Children[0];
        var moved = display.GetCounterpart(first)!;
        var change = result.Changes.Single();
        if (change.Kind != StructureChangeKind.Reordered || first.SourceIndex != 1 || moved.SourceIndex != 2 ||
            !Equals(first.GetSourcePath()[1].Key, input))
            throw new InvalidOperationException("Incorrect source position.");
        return $"Order [{string.Join(", ", change.BeforeOrder)}] → [{string.Join(", ", change.AfterOrder)}]" +
            $"   ID {input} index {first.SourceIndex} → {moved.SourceIndex}";
    }
}
