using System.Collections.Immutable;
using Immutive.StructuralView;

namespace Basics;

// <snippet basicModel>
public sealed record Point(int X, int Y);
public sealed record Item(
    [property: StructureSchemaKey] string Id,
    Point Position);
[GenerateStructureSchema("data")]
public sealed partial record Data(
    ImmutableArray<Item> Items);
// </snippet>

#if EDITING
[GenerateStructureEdits]
public sealed partial record Data;
#endif

internal sealed record BasicChange(string Id, int Before, int After);
internal sealed record BasicResult(
    int Count, int Total, BasicChange[] Changes,
    ImmutableArray<Item> BeforeRows, ImmutableArray<Item> Rows);
internal sealed record BasicField(string Name, string Kind, int Depth);
internal sealed record BasicSnapshot(BasicField[] Fields, Dictionary<string, BasicResult[]> Cases);

internal static class Basic
{
    internal static (Data, Data) Inputs(bool keepB)
    {
        // <snippet basicBefore>
        var before = new Data([
            new Item("A", new Point(10, 1)),
            new Item("B", new Point(20, 2))
        ]);
        // </snippet>
        if (keepB)
        {
            // <snippet basicKeep>
            var after = new Data([
                new Item("A", new Point(15, 1)),
                before.Items[1]
            ]);
            // </snippet>
            return (before, after);
        }
        else
        {
            // <snippet basicAfter>
            var after = new Data([
                new Item("A", new Point(15, 1)),
                new Item("B", new Point(25, 2))
            ]);
            // </snippet>
            return (before, after);
        }
    }

    internal static StructureComparison Both(Data before, Data after)
    {
        // <snippet basicBoth>
        StructureComparison diff =
            Data.StructureSchema
                .Compare(before, after);
        // </snippet>
        return diff;
    }

    private static StructureComparison A(Data before, Data after)
    {
        // <snippet basicA>
        StructureComparison diff =
            Data.StructureSchema
                .Select(Data.StructureFields.Items
                    .ByKey("A").Position.X)
                .Compare(before, after);
        // </snippet>
        return diff;
    }

    private static StructureComparison B(Data before, Data after)
    {
        // <snippet basicB>
        StructureComparison diff =
            Data.StructureSchema
                .Select(Data.StructureFields.Items
                    .ByKey("B").Position.X)
                .Compare(before, after);
        // </snippet>
        return diff;
    }

    internal static string Display(StructureComparison diff)
    {
        // <snippet basicDisplay>
        var style = new StructureStyle
        {
            NumberFormat = "D3"
        };
        var view = diff.ForDisplay(style);
        var markdown = view.RenderMarkdown();
        // </snippet>
        return markdown;
    }

#if EDITING
    internal static (int Original, int Draft) Edit(Data before)
    {
        // <snippet basicEdit>
        var edit = Data.StructureSchema
            .BeginEdit(before);
        var x = edit.Fields.Items
            .ByKey("A").Position.X;
        x.Set(15);
        var original = x.OriginalValue;
        var draft = x.Value;
        // </snippet>
        return (original, draft);
    }
#endif

    // Each ID occurs exactly once in each input.
    // 両方の入力に同じ ID が一つずつある場合の例です。
    internal static int Manual(Data before, Data after)
    {
        // <snippet basicManual>
        var count = 0;
        foreach (var (id, p) in before.Items)
        {
            var item = after.Items.Single(
                i => i.Id == id);
            if (item.Position.X != p.X) count++;
        }
        // </snippet>
        return count;
    }

    private static BasicResult Run(string scope, bool keepB)
    {
        var (before, after) = Inputs(keepB);
        var whole = Both(before, after);
        var selected = scope switch
        {
            "both" => whole,
            "a" => A(before, after),
            "b" => B(before, after),
            _ => throw new ArgumentOutOfRangeException(nameof(scope))
        };
        var changes = selected.Changes.Select(change => new BasicChange(
            change.Path.Select(s => s.Key).OfType<string>().Single(),
            (int)change.Before!.Value!, (int)change.After!.Value!)).ToArray();
        return new(changes.Length, whole.Changes.Count(), changes, before.Items, after.Items);
    }

    private static IEnumerable<BasicField> Fields(StructureFieldInfo? parent = null, int depth = 0)
    {
        var schema = Data.StructureSchema;
        foreach (var field in schema.GetFields(parent))
        {
            yield return new(field.MemberId!, field.Kind.ToString(), depth);
            // Show the item's members directly under the keyed sequence.
            // キー付きの繰り返しの直下に、要素のメンバーを並べます。
            var childParent = field.Kind == StructureFieldKind.Repeated
                ? schema.GetFields(field).Single()
                : field;
            foreach (var child in Fields(childParent, depth + 1))
                yield return child;
        }
    }

    internal static BasicSnapshot Snapshot() => new(
        Fields().ToArray(),
        new[] { "both", "a", "b" }.ToDictionary(scope => scope,
            scope => new[] { Run(scope, keepB: false), Run(scope, keepB: true) }));
}
