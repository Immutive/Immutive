using Immutive.StructuralView;

internal static class SnapshotComparison
{
    internal static void Measure()
    {
        const int count = 4096;
        var first = new Input(count, Pattern.First, keyed: true);
        var last = new Input(count, Pattern.Last, keyed: true);
        var same = first.Before;
        var schema = Order.StructureSchema;
        var items = schema.GetRepeat<Item>(nameof(Order.Items));
        var price = items.Element.GetField<decimal>(nameof(Item.UnitPrice));
        var all = schema.Select(items.All().Get(price));
        var one = schema.Select(items.ByKey(7).Get(price));
        // 先頭の単価は 1200 から 1200.5 に変わり、変更後だけが条件を満たす。
        var filtered = schema.Select(items.Where(price, p => p >= 1200.5m).Get(price));

        Console.WriteLine("# 同一の注文または別に作った改訂版を毎回比較。時間は 7 標本の中央値");
        Console.WriteLine("method\tcount\titerations\tmedian_us\tB/op");
        foreach (var (name, definition) in new[] { ("full", schema), ("all", all), ("one", one), ("where", filtered) })
        {
            Measure(name + "/same", 0, () => definition.Compare(same, same).Changes.Count());
            Measure(name + "/first", 1, () => definition.Compare(first.Before, first.After).Changes.Count());
            Measure(name + "/last", definition == one ? 0 : 1,
                () => definition.Compare(last.Before, last.After).Changes.Count());
        }

        var saved = all.Read(same);
        Measure("all/reuse", 0, () => all.CompareTrees(saved, saved).Changes.Count());
        Measure("all/read-once", 0, () =>
        {
            var tree = all.Read(same);
            return all.CompareTrees(tree, tree).Changes.Count();
        });

        static void Measure(string name, int expected, Func<int> read)
        {
            if (read() != expected) throw new InvalidOperationException($"{name} の変更数が不正です。");
            Measurements.Measure(name, count, read);
        }
    }
}
