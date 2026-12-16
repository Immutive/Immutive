using Immutive.StructuralView;

internal static class ShapeContracts
{
    internal static void CheckGrid()
    {
        var schema = StructureSchema.From<Warehouse>("warehouse");
        var input = (int[,])Array.CreateInstance(typeof(int), [2, 3], [-2, 4]);
        input[-2, 5] = 17;
        var after = (int[,])input.Clone();
        after[-2, 5] = 18;
        after[-1, 4] = 99;
        var grid = schema.GetFields().Single();
        var members = schema.GetFields(grid).ToArray();
        Check(members.Select(x => x.MemberId).Order().SequenceEqual(["Cells", "Shape"]));
        var cells = schema.GetRepeat<int>("Stock", "Cells");
        var selected = schema.Select(cells.ByCoordinate(-2, 5).Get(cells.Element.GetField<int>()));
        var saved = selected.SaveSelection();
        var restored = schema.RestoreSelection(saved);
        var value = restored.Read(new(input)).Values.Single();
        Check(value.Value is 17 && value.Path[^1].Key is IReadOnlyList<int> and [-2, 5]);
        Check(restored.Compare(new(input), new(after)).Changes.Single().After?.Value is 18);
        Check(restored.Read(new(new int[1, 2])).Values.Single().Status == StructureValueStatus.Missing);
        Check(restored.Read(new(null)).Values.Single().Status == StructureValueStatus.NullAncestor);
        Check(schema.Read(new(input)).RenderMarkdown().Contains("17", StringComparison.Ordinal));
    }

    internal static void CheckFlags()
    {
        var schema = StructureSchema.From<Shipment>("shipment");
        var input = new Shipment(Delivery.Tracked | Delivery.Frozen | (Delivery)4);
        var whole = StructureSchema.Define<Shipment>("options", b => b.Scalar("Options", x => x.Options));
        var packed = whole.Compare(input, new(Delivery.Tracked)).Changes.Single();
        Check(packed is { Kind: StructureChangeKind.Modified, After.Value: Delivery.Tracked });
        var flags = schema.GetFields().Single();
        Check(flags.Repetition == StructureRepeatKind.Set && flags.KeyType == typeof(Delivery));
        var bit = schema.GetFields(flags).Single();
        var selected = schema.Select(schema.GetSelection(bit, StructureElementSelector.All(flags)));
        var saved = selected.SaveSelection();
        var restored = schema.RestoreSelection(saved);
        Check(restored.Read(input).Values.Select(x => x.Value).SequenceEqual(
            new object[] { Delivery.Tracked, (Delivery)4, Delivery.Frozen }));
        Check(!restored.Read(new(0)).Values.Any());
        var changed = restored.Compare(input, new(Delivery.Frozen | Delivery.Tracked)).Changes.Single();
        Check(changed.Kind == StructureChangeKind.Removed && changed.Before?.Value is (Delivery)4);
        Check(schema.Read(input).RenderMarkdown().Contains("冷凍", StringComparison.Ordinal));
        var frozen = schema.Select(schema.GetSelection(bit, StructureElementSelector.ByKey(flags, Delivery.Frozen)));
        Check(frozen.Read(input).Values.Single().Value is Delivery.Frozen);
        try { frozen.SaveSelection(); }
        catch (NotSupportedException) { return; }
        throw new InvalidOperationException("列挙値による指定は保存できません。");
    }

    internal static void CheckParts()
    {
        var schema = StructureSchema.From<Part>("parts");
        Check(schema.IsRecursive);
        var parent = new Part(2, new(new(5, null)));
        var selected = schema.Select(schema.GetField<int>("Assembly", "Component", "Quantity"));
        var saved = selected.SaveSelection();
        var restored = schema.RestoreSelection(saved);
        Check(restored.Read(parent).Values.Single().Value is 5);
        Check(restored.Read(new(1, null)).Values.Single().Status == StructureValueStatus.NullAncestor);
        Check(restored.Compare(parent, new(8, new(new(3, null)))).Changes.Single().After?.Value is 3);
        Check(schema.Read(parent).RenderMarkdown().Contains("5", StringComparison.Ordinal));
    }

    private static void Check(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? expression = null)
    {
        if (!result) throw new InvalidOperationException(expression);
    }
}

internal sealed record Warehouse(int[,]? Stock);

[Flags]
internal enum Delivery : sbyte
{
    Tracked = 1,
    [StructureDisplayName("冷凍")] Frozen = sbyte.MinValue
}

internal sealed record Shipment(Delivery Options);
internal sealed record Part(int Quantity, AssemblyPlan? Assembly);
internal sealed record AssemblyPlan(Part Component);
