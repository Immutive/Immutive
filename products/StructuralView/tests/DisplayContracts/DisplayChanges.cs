using Immutive.StructuralView;
using OrderExample;

internal static partial class DisplayTree
{
    private static void CheckSides(StructureSchema<Order> schema)
    {
        var source = schema.Compare(OrderCase.Before(), OrderCase.After());
        var other = Style with { UICulture = new("en-US"), Culture = new("de-DE"), PathSeparator = " / " };
        var right = other.WithMember<Order>("Shipping", new() { Flatten = true, FlattenSeparator = " - " })
            .WithMember<Line>("Quantity", new() { Hidden = true });
        var screen = source.ForDisplay(Style, right);
        var fee = screen.Changes.Single(x => x.Change.Path is [{ MemberId: "Shipping" }, _]);
        Check(fee.Before is { Name: "送料", Depth: 2, Text: "1,200.00", Status: "変更" });
        Check(fee.After is { Name: "Delivery - Shipping fee", Depth: 1, Text: "1.500,50", Status: "Modified" });
        Check(fee.Before!.DirectChange == fee && fee.After!.RelatedChange == fee);
        Check(screen.GetCounterpart(fee.Before) == fee.After);
        var quantity = screen.Changes.Single(x => x.Change.Path is [_, _, { MemberId: "Quantity" }]);
        Check(quantity is { Visibility: StructureChangeVisibility.PartiallyVisible, Before: not null, After: null });
        Check(screen.GetCounterpart(quantity.Before!) is null && screen.PartiallyVisibleChangeCount == 1);
        Check(screen.GetSourceNode(quantity.Before!, StructureSide.After)?.Value is 2);
        Check(screen.GetSourceNode(quantity.Before!, StructureSide.Before)?.Value is 1);
        Check(quantity.Before!.GetSourceNode().Path.Equals(quantity.Before.GetSourcePath()));
        Check(screen.GetSourceNode(source.ForDisplay(Style).Before.Root!, StructureSide.Before) is null);

        // 平坦化で繰り上がった送料は左の親の直後で対応する。
        // The fee promoted by flattening still pairs immediately after the original parent on the left.
        var pairs = screen.EnumeratePairs().ToArray();
        int index = Array.FindIndex(pairs, p => p.After == fee.After);
        Check(index > 0 && pairs[index - 1] is ({ Name: "配送" }, null) && pairs[index].Before == fee.Before);
        Check(screen.After.EnumerateNodes().First() is { Depth: 0, SourceIndex: null, DisplayIndex: null });
        Check(fee.After!.EnumerateNodes().Single() == fee.After);
        var hidden = Style with { HiddenPaths = [StructurePath.Root] };
        var allHidden = source.ForDisplay(hidden);
        Check(!allHidden.EnumeratePairs().Any() && !allHidden.Before.EnumerateNodes().Any());
        Check(allHidden.Changes.All(x => x is { Visibility: StructureChangeVisibility.Hidden, Before: null, After: null }));
        Check(source.ForDisplay(hidden, Style).EnumeratePairs().All(p => p.Before is null && p.After is not null));
        Check(source.ForDisplay(Style, hidden).EnumeratePairs().All(p => p.After is null && p.Before is not null));
        Reject(() => source.ForDisplay(Style, right with { DifferencesOnly = false }));
        Reject(() => screen.GetSourceNode(fee.Before, StructureSide.Both));
        Reject(() => screen.EnumeratePairs((StructureComparisonOrder)99));
    }

    private static void CheckEvents(StructureSchema<Order> schema)
    {
        var order = OrderCase.Before();
        var added = order with { Lines = [order.Lines[1], new(9, 70m, 2), order.Lines[0]] };
        var style = Style.WithMember<Line>("UnitPrice", new() { Hidden = true });
        var screen = schema.Compare(order, added).ForDisplay(style);
        var entry = screen.Changes.Single(c => c.Change.Kind == StructureChangeKind.Added);
        Check(entry is { Before: null, After: { Depth: 2, SourceIndex: 1, DisplayIndex: 1 },
            Visibility: StructureChangeVisibility.PartiallyVisible });
        var line = entry.After!;
        Check(line.DirectChange == entry && line.RelatedChange == entry && line.Role == StructureDisplayRole.Node);
        Check(line.Children.Count > 0 && line.Children.All(n => n.DirectChange is null && n.RelatedChange == entry));
        Check(line.EnumerateNodes().SequenceEqual(new[] { line }.Concat(line.Children)));
        Check(screen.GetSourceNode(line, StructureSide.Before) is null);
        var reversed = schema.Compare(added, order).ForDisplay(style);
        var removed = reversed.Changes.Single(c => c.Change.Kind == StructureChangeKind.Removed);
        Check(removed.After is null && removed.Before!.Children.All(n => n.RelatedChange == removed));

        // 優先順が変わっても、非優先側だけの明細 9 はその側で次に並ぶ明細 7 の直前に置く。
        // Line 9 exists only on the secondary side. Put it before the next common line there, line 7.
        static int[] Keys(StructureDisplayComparison view, StructureComparisonOrder order) => view.EnumeratePairs(order)
            .Select(p => p.Before ?? p.After!).Where(n => n.Depth == 2 && n.SourceIndex.HasValue)
            .Select(n => (int)n.GetSourcePath()[1].Key!).ToArray();
        Check(Keys(screen, StructureComparisonOrder.Before).SequenceEqual([9, 7, 8]));
        Check(Keys(screen, StructureComparisonOrder.After).SequenceEqual([8, 9, 7]));
        Check(Keys(reversed, StructureComparisonOrder.After).SequenceEqual([9, 7, 8]));
        var first = screen.After.Root!.Children.Single().Children[0];
        Check(screen.GetSourceIndex(first, StructureSide.Before) == 1);
        Check(screen.GetSourceIndex(first, StructureSide.After) == 0);
        var hidden = style with { HiddenPaths = [first.GetSourcePath()] };
        var partial = schema.Compare(order, added).ForDisplay(hidden, style);
        var shown = partial.After.Root!.Children.Single().Children.First();
        Check(partial.GetCounterpart(shown) is null && partial.GetSourceIndex(shown, StructureSide.Before) == 1);
        var onlyLast = schema.Read(added).ForDisplay(style with { HiddenPaths = [line.GetSourcePath(), first.GetSourcePath()] });
        Check(onlyLast.EnumerateNodes().Single(n => n.SourceIndex.HasValue) is { SourceIndex: 2, DisplayIndex: 0 });

        var boundary = schema.Compare(order with { Shipping = null! }, order).ForDisplay(Style);
        var change = boundary.Changes.Single();
        Check(change is { Before.IsBoundary: true, After.IsBoundary: true, Visibility: StructureChangeVisibility.Visible });
        Check(change.After!.Children.Single().RelatedChange == change);
        Check(change.After.Children.Single().DirectChange is null);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("無効な表示設定が受理されました。");
    }
}
