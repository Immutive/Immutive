using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Immutive.StructuralView;

namespace Basics;

// <snippet basicModel>
[GenerateStructureSchema("data")]
public sealed record Data(
    ImmutableArray<Item> Items);
public sealed record Item(
    [property: StructureSchemaKey] string Id,
    Point Position);
public sealed record Point(int X, int Y);
// </snippet>

internal sealed record BasicChange(string Id, int Before, int After);
internal sealed record BasicResult(
    int Count, int Total, BasicChange[] Changes,
    ImmutableArray<Item> BeforeRows, ImmutableArray<Item> Rows);

[JsonSerializable(typeof(BasicResult))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class BasicJson : JsonSerializerContext;

internal static class Basic
{
    internal static (Data, Data) Inputs(bool keepB)
    {
        // <snippet basicInputs>
        var before = new Data([
            new Item("A", new Point(10, 1)),
            new Item("B", new Point(20, 2))
        ]);
        var after = new Data([
            new Item("A", new Point(15, 1)),
            new Item("B", new Point(25, 2))
        ]);
        // </snippet>
        if (keepB)
        {
            // <snippet basicKeep>
            after = after with
            {
                Items = [after.Items[0], before.Items[1]]
            };
            // </snippet>
        }
        return (before, after);
    }

    private static StructureComparison Both(Data before, Data after)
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
        var items = Data.StructureFields.Items;
        StructureComparison diff =
            Data.StructureSchema
                .Select(items.ByKey("A").Position.X)
                .Compare(before, after);
        // </snippet>
        return diff;
    }

    private static StructureComparison B(Data before, Data after)
    {
        // <snippet basicB>
        var items = Data.StructureFields.Items;
        StructureComparison diff =
            Data.StructureSchema
                .Select(items.ByKey("B").Position.X)
                .Compare(before, after);
        // </snippet>
        return diff;
    }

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

    internal static BasicResult Run(string scope, bool keepB)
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

    internal static string RunJson(string scope = "both", bool keepB = false) =>
        JsonSerializer.Serialize(Run(scope, keepB), BasicJson.Default.BasicResult);
}
