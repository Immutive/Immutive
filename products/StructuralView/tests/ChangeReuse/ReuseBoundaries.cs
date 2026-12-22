using System.Runtime.CompilerServices;
using Immutive.StructuralView;

internal static partial class ReuseBoundaries
{
    internal static void Check()
    {
        DifferentPartners();
        FailedPredicate();
        MissingKeys();
        ReleasePartner();
        DetachedSides();
        FilteredSides();
        SameSnapshot();
        SameFailure();
    }

    private static void ReleasePartner()
    {
        foreach (var display in new[] { false, true })
        {
            var (remaining, key) = ReadOneSide(display);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert(!key.IsAlive);
            Assert(!remaining.Values.Any());
        }
    }

    // 片方が条件を満たせば、もう一方の判定は未評価のまま残る。
    // その判定が、比較を終えた相手のキーを参照し続けないこと。
    // A match on one side can leave the other predicate unevaluated.
    // The pending predicate must release the key from its previous comparison partner.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (StructureTree, WeakReference) ReadOneSide(bool display)
    {
        var line = StructureSchema.Define<Line>("line", b => b.Scalar("Price", x => x.UnitPrice));
        var order = StructureSchema.Define<Order>("order", b => b.Repeat("Lines", x => x.Lines, line));
        var batch = StructureSchema.Define<Batch>("batch",
            b => b.Repeat("Orders", x => x.Orders, x => x.Id, order, StringComparer.OrdinalIgnoreCase));
        var orders = batch.GetRepeat<Order>("Orders");
        var lines = orders.All().Repeat(orders.Element.GetRepeat<Line>("Lines"));
        var price = lines.Element.GetField<decimal>("Price");
        var match = display
            ? lines.WhereDisplayValue(price, new(), text => text == "150")
            : lines.Where(price, value => value >= 100m);
        var selected = batch.Select(match.Get(price));
        var key = new string('A', 20);
        var left = selected.Read(new([new(key, [new("1", 150)])]));
        var right = selected.Read(new([new(new string('a', 20), [new("1", 90)])]));
        var comparison = selected.CompareTrees(left, right);
        Assert(comparison.Before.Values.Single().Value is 150m);
        return (right, new(key));
    }

    private static StructureSchema<Order> Define(Func<Line, decimal> read)
    {
        var line = StructureSchema.Define<Line>("line", b => b.Scalar("Price", read));
        return StructureSchema.Define<Order>("order", b =>
            b.Repeat("Lines", order => order.Lines, l => l.Id, line, StringComparer.OrdinalIgnoreCase));
    }

    private static void DifferentPartners()
    {
        int reads = 0, tests = 0;
        var schema = Define(line => { Interlocked.Increment(ref reads); return line.UnitPrice; });
        var lines = schema.GetRepeat<Line>("Lines");
        var price = lines.Element.GetField<decimal>("Price");
        var selected = schema.Select(lines.Where(price, p =>
        {
            Interlocked.Increment(ref tests);
            return p >= 100m;
        }).Get(price));

        // 単独では c だけ。相手により a または b も比較に含まれる。
        // Only c matches on its own. Depending on the other input, the comparison also includes a or b.
        var original = new Order("base", [new("a", 50), new("b", 20), new("c", 120)]);
        var first = new Order("first", [new("C", 120), new("A", 100), new("B", 20)]);
        var second = new Order("second", [new("B", 110), new("D", 150)]);
        var shared = selected.Read(original);
        var forward = selected.CompareTrees(shared, selected.Read(first));
        var backward = selected.CompareTrees(selected.Read(second), shared);
        Assert(reads == 0 && tests == 0);

        Parallel.Invoke(
            () => Assert(forward.Changes.Any(c => c.Kind == StructureChangeKind.Reordered)),
            () => Assert(backward.Changes.Count() == 3),
            () => Assert(backward.After.Values.Select(v => v.Value).SequenceEqual([20m, 120m])),
            () => Assert(shared.Values.Single().Value is 120m));

        var path = forward.Before.Values.First().Path;
        Assert(forward.Before.TryGetNode(path, out var a) && a.Value is 50m);
        Assert(!backward.After.TryGetNode(path, out _) && !shared.TryGetNode(path, out _));
        Assert(reads == 8 && tests == 8);

        Same(selected.Compare(original, first), forward);
        Same(selected.Compare(second, original), backward);
        Assert(shared.Values.Single().Value is 120m);
    }

    private static void FailedPredicate()
    {
        int attempts = 0;
        var failure = new ArithmeticException();
        var schema = Define(line => line.UnitPrice);
        var lines = schema.GetRepeat<Line>("Lines");
        var price = lines.Element.GetField<decimal>("Price");
        var selected = schema.Select(lines.Where(price, p =>
        {
            if (p >= 0) return p >= 100m;
            Interlocked.Increment(ref attempts);
            throw failure;
        }).Get(price));

        var invalidPrice = new Order("bad", [new("a", -1)]);
        var lowPrice = new Order("valid", [new("a", 50)]);
        ExpectFailure(() => selected.Compare(invalidPrice, lowPrice).Changes.Count());
        Assert(attempts == 1);

        attempts = 0;
        var bad = selected.Read(invalidPrice);
        var valid = selected.Read(lowPrice);
        var forward = selected.CompareTrees(bad, valid);
        var backward = selected.CompareTrees(valid, bad);
        Assert(attempts == 0);
        Parallel.Invoke(
            () => ExpectFailure(() => forward.Changes.Count()),
            () => ExpectFailure(() => backward.Before.Values.Count()),
            () => ExpectFailure(() => bad.Values.Count()));
        Assert(attempts == 1 && !valid.Values.Any());

        void ExpectFailure(Action read)
        {
            try { read(); }
            catch (ArithmeticException e) when (ReferenceEquals(e, failure)) { return; }
            throw new InvalidOperationException("条件判定の失敗を確認できません。");
        }
    }

    private static void MissingKeys()
    {
        int reads = 0;
        var schema = Define(line => { reads++; return line.UnitPrice; });
        var lines = schema.GetRepeat<Line>("Lines");
        var price = lines.Element.GetField<decimal>("Price");
        var a = lines.ByKey("a").Get(price);
        var b = lines.ByKey("b").Get(price);
        var selected = schema.Select(a, b);
        var before = new Order("before", []);
        var after = new Order("after", [new("B", 100)]);
        var left = selected.Read(before);
        // 同じスキーマから同じ指定で作った選択も、それぞれ独立した取得元になる。
        // Selecting the same fields twice from one schema creates two independent sources for reads.
        var other = schema.Select(a, b);
        try
        {
            selected.CompareTrees(other.Read(after), left);
            throw new InvalidOperationException("別のインスタンスの選択を受け入れました。");
        }
        catch (ArgumentException) { Assert(reads == 0); }

        var comparison = selected.CompareTrees(left, selected.Read(after));
        Same(selected.Compare(before, after), comparison);
        var path = comparison.After.Values.Last().Path;
        Assert(!comparison.Before.TryGetNode(path, out _) && comparison.After.TryGetNode(path, out _));
    }

    private static void Same(StructureComparison expected, StructureComparison actual)
    {
        static IEnumerable<(int?, StructureValueStatus, StructurePath, object?)> Values(StructureTree tree)
            => tree.Values.Select(v => (v.SelectionIndex, v.Status, v.Path, v.Value));

        Assert(Values(expected.Before).SequenceEqual(Values(actual.Before)));
        Assert(Values(expected.After).SequenceEqual(Values(actual.After)));
        Assert(expected.Changes.Select(c => (c.Kind, c.Path))
            .SequenceEqual(actual.Changes.Select(c => (c.Kind, c.Path))));
        foreach (var (x, y) in expected.Changes.Zip(actual.Changes))
            Assert(x.BeforeOrder.SequenceEqual(y.BeforeOrder) && x.AfterOrder.SequenceEqual(y.AfterOrder));
    }

    private static void Assert(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
