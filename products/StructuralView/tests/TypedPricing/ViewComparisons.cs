using System.Runtime.CompilerServices;
using Immutive.StructuralView;

internal static class ViewComparisons
{
    private sealed record Item(string Code, int Amount);
    private sealed record Price(int Amount);

    private sealed class ConstantHash : IEqualityComparer<string>
    {
        public int GetHashCode(string value) => 0;
        public bool Equals(string? a, string? b) => StringComparer.OrdinalIgnoreCase.Equals(a, b);
    }

    private sealed class Cost
    {
        internal int Maps, Reads, Keys;
    }

    private static StructureSchema<Item[]> Create(Cost cost, bool keyed = true,
        Func<Item, Price>? map = null, bool single = false)
    {
        var line = StructureSchema.Define<Item>("item", b => b.Scalar("Amount", x => x.Amount));
        var order = StructureSchema.Define<Item[]>("items", b =>
        {
            if (keyed) b.Repeat("Items", x => x, x => { Interlocked.Increment(ref cost.Keys); return x.Code; },
                line, new ConstantHash());
            else b.Repeat("Items", x => x, line);
        });
        var prices = StructureSchema.Define<Price>("pricing", b =>
        {
            b.Scalar("Tax", x => { Interlocked.Increment(ref cost.Reads); return x.Amount; });
            b.Scalar("Gross", x => { Interlocked.Increment(ref cost.Reads); return x.Amount * 11; });
            b.Scalar<int>("Unused", _ => throw new Exception("選択外の値を読みました。"));
        });
        var items = order.GetRepeat<Item>("Items");
        var quote = order.Extend(items, prices, item =>
        {
            Interlocked.Increment(ref cost.Maps);
            return map is null ? new Price(item.Amount) : map(item);
        }, out var view);
        var tax = items.All().Get(view.Get(prices.GetField<int>("Tax")));
        var gross = items.All().Get(view.Get(prices.GetField<int>("Gross")));
        var selection = single ? quote.Select(tax) : quote.Select(tax, gross);
        return quote.RestoreSelection(selection.SaveSelection());
    }

    internal static void Check()
    {
        foreach (bool single in new[] { true, false })
        {
            Examine(single, readFirst: false);
            Examine(single, readFirst: true);
        }
        Boundaries();
        Failure();
        for (int i = 0; i < 3; i++) Reentry(i);
    }

    private static void Examine(bool single, bool readFirst)
    {
        var cost = new Cost();
        var schema = Create(cost, single: single);
        var before = schema.Read([new("a", 10), new("b", 20), new("c", 30)]);
        var after = schema.Read([new("B", 20), new("A", 11), new("d", 40)]);
        if (readFirst) Require(before.Values.First().Value is 10);
        var comparison = schema.CompareTrees(before, after);
        var expected = single ? 4 : 5;
        if (!readFirst) Require(cost.Maps == 0);
        var changes = comparison.Changes.ToArray();
        Require(changes.Length == expected);
        Require(changes[^1].Kind == StructureChangeKind.Reordered);
        Require(changes.Single(c => c.Kind == StructureChangeKind.Added).Path[1].Key is "d");
        Require(changes.Single(c => c.Kind == StructureChangeKind.Removed).Path[1].Key is "c");
        var modified = changes.Where(c => c.Kind == StructureChangeKind.Modified).ToArray();
        Require(modified.Select(c => c.Path[^1].MemberId).SequenceEqual(single ? ["Tax"] : ["Gross", "Tax"]));
        foreach (var change in modified)
        {
            Require(change.Before!.Path[1].Key is "a" && change.After!.Path[1].Key is "A");
            Require(change.Path[2].MemberId == "catalog:pricing");
            Require(schema.TryGetField(change, out var field) && field.MemberId == change.Path[^1].MemberId);
        }
        Require(cost.Maps == 4 && cost.Keys == 6 && cost.Reads == (single ? 4 : 8));
        var display = comparison.ForDisplay(new());
        foreach (var change in modified)
        {
            var pair = display.Changes.Single(c => ReferenceEquals(c.Change, change));
            Require(pair.Before is not null && pair.After is not null);
            Require(pair.Before!.GetSourcePath().Equals(change.Before!.Path));
            Require(pair.After!.GetSourcePath().Equals(change.After!.Path));
        }
        _ = comparison.RenderHtml();
        _ = comparison.RenderMarkdown();
        Require(comparison.Before.Values.Count() == (single ? 3 : 6));
        Require(comparison.After.Values.Count() == (single ? 3 : 6));
        Require(schema.CompareTrees(after, before).Changes.Count() == expected);
        Require(cost.Maps == 6 && cost.Keys == 6 && cost.Reads == (single ? 6 : 12));
    }

    private static void Boundaries()
    {
        var cost = new Cost();
        var positional = Create(cost, keyed: false, map: item => item.Amount == 0 ? null! : new(item.Amount));
        var comparison = positional.Compare([new("a", 1), null!, new("b", 0)],
            [new("a", 2), new("b", 2), new("c", 1), new("d", 2)]);
        Require(comparison.HasChanges && cost.Maps == 2 && cost.Reads == 2);
        var changes = comparison.Changes.ToArray();
        Require(changes.Length == 5);
        Require(changes[0].Path is [_, { Index: 0 }, _, { MemberId: "Gross" }]);
        Require(changes[2].Path is [_, { Index: 1 }]);
        Require(changes[3].Path is [_, { Index: 2 }, { MemberId: "catalog:pricing" }]);
        Require(changes[4] is { Kind: StructureChangeKind.Added, AfterIndex: 3 });
        Require(cost.Maps == 4 && cost.Reads == 4);
    }

    private static void Failure()
    {
        var cost = new Cost();
        var failure = new InvalidOperationException("単価の取得に失敗しました。");
        var schema = Create(cost, map: _ => throw failure);
        var comparison = schema.Compare([new("a", 1)], [new("a", 2)]);
        Parallel.For(0, 16, i =>
        {
            try
            {
                if (i % 2 == 0) _ = comparison.Changes.First();
                else _ = comparison.Before.Values.First();
            }
            catch (InvalidOperationException ex) when (ReferenceEquals(ex, failure)) { return; }
            throw new Exception("取得エラーが共有されません。");
        });
        Require(cost.Maps == 1 && cost.Reads == 0);
    }

    private static void Reentry(int mode)
    {
        var cost = new Cost();
        StructureComparison comparison = null!;
        var schema = Create(cost, map: item =>
        {
            if (item.Amount == 1)
            {
                try
                {
                    if (mode == 2) _ = comparison.ForDisplay(new());
                    else if (mode == 1) _ = comparison.Before.Root.Children.Single().Children.Single().Children.Single();
                    else _ = comparison.Before.Values.First();
                }
                catch (InvalidOperationException) { return new(1); }
                throw new Exception("同じ変換への再入を許しました。");
            }
            return new(item.Amount);
        });
        comparison = schema.Compare([new("a", 1)], [new("a", 2)]);
        Require(comparison.Changes.Count() == 2);
        Require(comparison.Before.Values.First().Value is 1);
        Require(comparison.Before.Root.Children.Single().Children.Single().Children.Single().Children.Count == 2);
        Require(comparison.ForDisplay(new()).Changes.Count == 2);
        Require(cost.Maps == 2 && cost.Reads == 4);
    }

    private static void Require(bool ok, [CallerArgumentExpression(nameof(ok))] string? detail = null)
    {
        if (!ok) throw new Exception(detail);
    }
}
