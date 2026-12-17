using System.Runtime.CompilerServices;
using Immutive.StructuralView;

internal static partial class ReuseBoundaries
{
    private static void DetachedSides()
    {
        var full = Define(line => line.UnitPrice);
        var lines = full.GetRepeat<Line>("Lines");
        var price = lines.Element.GetField<decimal>("Price");
        var all = full.Select(lines.All().Get(price));
        var one = full.Select(lines.ByKey("a").Get(price));
        var sides = new List<(StructureTree Tree, WeakReference Other, decimal Price)>();
        foreach (var schema in new[] { full, all, one })
        foreach (bool fromTrees in new[] { false, true })
        foreach (bool keepBefore in new[] { false, true })
        foreach (var mode in Enum.GetValues<Enumeration>())
            sides.Add(KeepSide(schema, fromTrees, keepBefore, mode));

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        foreach (var (tree, other, expected) in sides)
        {
            Assert(!other.IsAlive);
            var value = tree.Values.First();
            Assert(Equals(value.Value, expected) && tree.TryGetNode(value.Path, out var found) &&
                Equals(found.Value, expected));
        }
    }

    private enum Enumeration { None, Partial, Complete }

    // 比較の作業領域やローカル変数を GC の対象外に残さず、片側の結果だけを持ち帰る。
    // Return only one side so the test's locals and temporary comparison state can be collected.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (StructureTree, WeakReference, decimal) KeepSide(StructureSchema<Order> schema,
        bool fromTrees, bool keepBefore, Enumeration mode)
    {
        var before = new Order("order", [new("a", 100), new("b", 200)]);
        var after = new Order("order", [new("A", 50), new("B", 70)]);
        var comparison = fromTrees ? schema.CompareTrees(schema.Read(before), schema.Read(after)) : schema.Compare(before, after);
        var tree = keepBefore ? comparison.Before : comparison.After;
        if (mode == Enumeration.Partial) _ = comparison.Changes.First();
        if (mode == Enumeration.Complete)
        {
            var changes = comparison.Changes.ToArray();
            Assert(changes.Length != 0 && changes.SequenceEqual(comparison.Changes));
            _ = tree.Root;
            _ = tree.Values.ToArray();
        }
        return (tree, new(keepBefore ? after.Lines : before.Lines), keepBefore ? 100m : 50m);
    }

    private static void FilteredSides()
    {
        var full = Define(line => line.UnitPrice);
        var lines = full.GetRepeat<Line>("Lines");
        var price = lines.Element.GetField<decimal>("Price");
        var high = full.Select(lines.Where(price, x => x >= 100).Get(price));
        var display = full.Select(lines.WhereDisplayValue(price, new(), text => text == "100").Get(price));
        var before = new Order("order", [new("a", 100)]);
        var after = new Order("order", [new("A", 50)]);
        foreach (var schema in new[] { high, display })
        foreach (var (left, right) in new[] { (before, after), (after, before) })
        foreach (var result in new[] { schema.Compare(left, right), schema.CompareTrees(schema.Read(left), schema.Read(right)) })
        {
            // 条件から外れる側も、相手の判定が必要。値一覧を先に開いた場合にも変更を保つ。
            // The side that fails the filter still needs the other side's match, even when values are read first.
            var low = left == after ? result.Before : result.After;
            var value = low.Values.Single();
            Assert(value.Value is 50m && low.TryGetNode(value.Path, out var node) && node.Value is 50m);
            Assert(result.Changes.Single().Kind == StructureChangeKind.Modified);
        }
    }

    private static void SameSnapshot()
    {
        int reads = 0, tests = 0;
        var full = Define(line => { Interlocked.Increment(ref reads); return line.UnitPrice; });
        var lines = full.GetRepeat<Line>("Lines");
        var price = lines.Element.GetField<decimal>("Price");
        var all = full.Select(lines.All().Get(price));
        var where = full.Select(lines.Where(price, x =>
        {
            Interlocked.Increment(ref tests);
            return x >= 100;
        }).Get(price));
        var order = new Order("order", [new("a", 100)]);
        foreach (var schema in new[] { full, all, where })
        {
            reads = tests = 0;
            var result = schema.Compare(order, order);
            Assert(!result.HasChanges && !result.Changes.Any());
            Assert(schema.VisitChanges(order, order, new NoChange()));
            Assert(reads == 0 && tests == 0);
            Parallel.Invoke(
                () => Assert(result.Before.Values.Single().Value is 100m),
                () => Assert(result.After.Root.EnumerateScalars().Single().Value is 100m));
            Assert(reads == 1 && tests == (schema == where ? 1 : 0));

            var saved = schema.Read(order);
            Assert(!schema.CompareTrees(saved, saved).HasChanges && reads == 1);
            var separate = schema.CompareTrees(saved, schema.Read(order));
            Assert(!separate.HasChanges && separate.Before.Values.Single().Value is 100m &&
                separate.After.Values.Single().Value is 100m && reads == 3);
        }

        // 同値でもルート参照が異なる注文は、通常どおり二つの入力として扱う。
        // Equal orders with distinct root references still require two independent inputs.
        reads = 0;
        var copy = order with { };
        Assert(order == copy && !ReferenceEquals(order, copy));
        var equal = all.Compare(order, copy);
        Assert(!equal.HasChanges && equal.Before.Values.Single().Value is 100m &&
            equal.After.Values.Single().Value is 100m && reads == 2);
    }

    private static void SameFailure()
    {
        int attempts = 0;
        var full = Define(_ =>
        {
            Interlocked.Increment(ref attempts);
            throw new ArithmeticException();
        });
        var lines = full.GetRepeat<Line>("Lines");
        var selected = full.Select(lines.ByKey("a").Get(lines.Element.GetField<decimal>("Price")));
        var order = new Order("order", [new("a", 100)]);
        var result = selected.Compare(order, order);
        Assert(!result.HasChanges && !result.Changes.Any() && selected.VisitChanges(order, order, new NoChange()));
        Assert(attempts == 0);
        var error = Failure(() => result.After.Values.Single());
        Assert(ReferenceEquals(error, Failure(() => result.Before.Root.EnumerateScalars().Single())));
        Assert(!result.HasChanges && attempts == 1);

        static ArithmeticException Failure(Action read)
        {
            try { read(); }
            catch (ArithmeticException error) { return error; }
            throw new InvalidOperationException("取得時の例外がありません。");
        }
    }

    private sealed class NoChange : IStructureChangeVisitor
    {
        public bool Modified<T>(in StructureVisitPath path, T before, T after)
            => throw new InvalidOperationException("同じ参照に値の変更があります。");
        public bool Structural(StructureChange change)
            => throw new InvalidOperationException("同じ参照に構造の変更があります。");
    }
}
