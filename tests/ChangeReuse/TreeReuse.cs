using System.Runtime.CompilerServices;
using Immutive.StructuralView;

internal static class TreeReuse
{
    internal static void Check()
    {
        Search();
        CompareOnce();
        PriceFilter();
        Failure();
    }

    private static StructureSchema<Order> Define(Func<Line, decimal> read, bool exact = false)
    {
        var line = StructureSchema.Define<Line>("line", b => b.Scalar("UnitPrice", read));
        return StructureSchema.Define<Order>("order", b =>
            b.Repeat("Lines", x => x.Lines, x => x.Id, line,
                exact ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase, policyId: exact ? "exact" : "ignore-case"));
    }

    private static void Search()
    {
        int reads = 0;
        decimal Read(Line line) { reads++; return line.UnitPrice; }
        var schema = Define(Read);
        var lines = schema.GetRepeat<Line>("Lines");
        var price = lines.Element.GetField<decimal>("UnitPrice");
        StructureSelection<Order> Choose(string key) => lines.ByKey(key).Get(price);

        var order = new Order("order", [new("a", 100), new("b", 200)]);
        var requested = schema.Select(Choose("B"), Choose("c"), Choose("d")).Read(order);
        var values = requested.Values.ToArray();
        Assert(reads == 1 && values is [
            { Value: 200m, Path: [_, { Key: "b" }, _] },
            { Status: StructureValueStatus.Missing, SelectionIndex: 1, Node: null },
            { Status: StructureValueStatus.Missing, SelectionIndex: 2, Node: null }]);
        Assert(values[1].Path.Equals(values[2].Path));

        // 既知のパスを別の選択で探す。対象に達するまでに先頭の単価も読む。
        var path = values[0].Path;
        var all = schema.Select(lines.All().Get(price)).Read(order);
        Assert(reads == 1);
        Assert(all.Values.First(v => v.Path.Equals(path)).Value is 200m && reads == 3);
        var index = all.Values.ToDictionary(v => v.Path);
        Assert(index[path].Value is 200m && all.Root.Children[0].Children[1].Children[0].Value is 200m && reads == 3);

        // 同じキーの表記でも、照合規則の異なる注文の位置は索引に混ぜない。
        var exact = Define(Read, exact: true);
        var other = exact.Read(order).Values.Last();
        Assert(schema.Id == exact.Id && other.Path[1].Key is "b" && !index.ContainsKey(other.Path) && reads == 5);

        // 同じ規則、同じ項目 ID でも、取得関数の意味までパスでは検証できない。
        var discounted = Define(line => line.UnitPrice / 2);
        var discount = discounted.Read(order).Values.Last();
        Assert(schema.Id == discounted.Id && discount.Path.Equals(path));
        Assert(discount.Value is 100m && index[discount.Path].Value is 200m);
    }

    private static void CompareOnce()
    {
        var before = new Order("order", [new("a", 100)]);
        var after = new Order("order", [new("A", 50)]);
        (int Before, int After) reads = (0, 0);
        var schema = Define(line =>
        {
            if (ReferenceEquals(line, before.Lines[0])) reads.Before++;
            else reads.After++;
            return line.UnitPrice;
        });
        var prior = schema.Read(before);
        Assert(prior.Values.Single().Value is 100m && reads == (1, 0));

        // 先に Read した単価は別の評価。両入力があれば Compare から片側だけを先に表示できる。
        var comparison = schema.Compare(before, after);
        Assert(reads == (1, 0));
        Assert(comparison.Before.Values.Single().Value is 100m && reads == (2, 0));
        Assert(comparison.Changes.Single() is { Before.Value: 100m, After.Value: 50m } && reads == (2, 1));
        Assert(comparison.After.Values.Single().Value is 50m && prior.Values.Single().Value is 100m && reads == (2, 1));
    }

    private static void PriceFilter()
    {
        int reads = 0;
        var schema = Define(line => { reads++; return line.UnitPrice; });
        var lines = schema.GetRepeat<Line>("Lines");
        var price = lines.Element.GetField<decimal>("UnitPrice");
        var selected = schema.Select(lines.Where(price, x => x >= 100m).Get(price));
        var before = new Order("order", [new("a", 100)]);
        var after = new Order("order", [new("A", 50)]);

        // 各入力だけで絞り込むと、値下げした明細は変更後の結果から消える。
        Assert(selected.Read(before).Values.Single().Value is 100m);
        Assert(!selected.Read(after).Values.Any() && reads == 2);

        // 比較では変更前が条件を満たすので、変更後の単価にも到達できる。
        var comparison = selected.Compare(before, after);
        Assert(comparison.After.Values.Single().Value is 50m && reads == 4);
        Assert(comparison.Changes.Single() is { Kind: StructureChangeKind.Modified, Before.Value: 100m, After.Value: 50m });
        Assert(comparison.Before.Values.Single().Value is 100m && reads == 4);
    }

    private static void Failure()
    {
        int attempts = 0;
        var error = new InvalidOperationException("単価を取得できません。");
        var schema = Define(line =>
        {
            if (line.UnitPrice >= 0) return line.UnitPrice;
            attempts++;
            throw error;
        });
        var order = new Order("order", [new("a", 100), new("b", -1)]);
        var tree = schema.Read(order);
        Assert(tree.Values.First().Value is 100m && attempts == 0);
        ExpectFailure(tree);
        ExpectFailure(tree);
        Assert(attempts == 1 && tree.Values.First().Value is 100m);
        ExpectFailure(schema.Read(order));
        Assert(attempts == 2);

        void ExpectFailure(StructureTree result)
        {
            try { _ = result.Values.Last(); }
            catch (InvalidOperationException e) when (ReferenceEquals(e, error)) { return; }
            throw new InvalidOperationException("到達した項目の例外を確認できません。");
        }
    }

    private static void Assert(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
