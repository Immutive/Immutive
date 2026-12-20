#if EDITING
using System.Collections.Immutable;
using Immutive.StructuralView;

namespace Basics;

// <snippet listModel>
[GenerateStructureSchema("series"), GenerateStructureEdits]
public sealed record Series(ImmutableArray<int> Values);
// </snippet>

// <snippet layers>
[GenerateStructureSchema("drawing"), GenerateStructureEdits]
public sealed record Drawing(ImmutableArray<Layer> Layers);

public sealed record Layer(
    [property: StructureSchemaKey] string Id,
    ImmutableArray<Marker> Items);

public sealed record Marker(
    [property: StructureSchemaKey] string Id,
    int X);
// </snippet>

internal static class Lists
{
    internal static void Run(TextWriter? output = null)
    {
        // <snippet listEdit>
        var series = new Series([5, 5]);
        var edit = Series.StructureSchema.BeginEdit(series);
        edit.EnableHistory(5);
        edit.Fields.Values.ByIndex(1).Set(6);
        // </snippet>
        if (!edit.TryBuild(out var result, out _) || result.Values is not [5, 6] ||
            series.Values is not [5, 5])
            throw new InvalidOperationException("Only the second value should change.");
        output?.WriteLine($"Original: [{string.Join(", ", series.Values)}]");
        output?.WriteLine($"Draft: [{string.Join(", ", result.Values)}]");
        if (!edit.Undo() || edit.HasChanges)
            throw new InvalidOperationException("Undo should restore the original pair.");
        output?.WriteLine($"Undo: [{edit.Fields.Values.ByIndex(0).Value}, {edit.Fields.Values.ByIndex(1).Value}]");
        if (!edit.Redo() || edit.Fields.Values.ByIndex(1).Value != 6)
            throw new InvalidOperationException("Redo should edit the second value again.");
        output?.WriteLine($"Redo: [{edit.Fields.Values.ByIndex(0).Value}, {edit.Fields.Values.ByIndex(1).Value}]");

        edit.Undo();
        edit.Fields.Values.Move(1, 0);
        if (!edit.HasChanges || !edit.TryBuild(out var swapped, out _) ||
            Series.StructureSchema.Compare(series, swapped).Changes.Any() ||
            !edit.Undo() || edit.HasChanges)
            throw new InvalidOperationException("Equal values can move without a snapshot difference.");

        // <snippet nestedEdit>
        var drawing = new Drawing([
            new Layer("front", [new Marker("A", 10)]),
            new Layer("back",  [new Marker("A", 20)])
        ]);
        var session = Drawing.StructureSchema.BeginEdit(drawing);
        var back = session.Fields.Layers.ByKey("back");
        back.Items.ByKey("A").X.Set(25);
        // </snippet>
        session.Fields.Layers.Move("back", 0);
        if (!session.TryBuild(out var next, out _) ||
            next.Layers is not [{ Id: "back", Items: [{ X: 25 }] },
                                { Id: "front", Items: [{ X: 10 }] }] ||
            drawing.Layers[1].Items[0].X != 20)
            throw new InvalidOperationException("Keep both row keys when reordering.");
        foreach (var layer in next.Layers)
        {
            var prior = drawing.Layers.Single(item => item.Id == layer.Id);
            var point = layer.Items.Single();
            output?.WriteLine($"{layer.Id}/{point.Id}.X: {prior.Items.Single().X} -> {point.X}");
        }
    }
}
#endif
