using System.Diagnostics;
using Immutive.StructuralView;

internal static class PriceSharing
{
    private const int Size = 512;
    private const int Rounds = 9;
    private static readonly string[] Fields = ["UnitPrice", "Total", "Tax"];
    private static int prices, conversions, keys;

    private sealed record Plan(string Name, StructureSchema<Item> Single,
        StructureSchema<Item[]> One, StructureSchema<Item[]> All);

    private static decimal Price(Item item)
    {
        prices++;
        return item.UnitPrice;
    }

    private static int Key(Item item)
    {
        keys++;
        return item.Id;
    }

    private sealed class PricedItem(Item item)
    {
        internal Item Item { get; } = item;
        internal Lazy<decimal> UnitPrice { get; } = new(() => Price(item));
    }

    private static PricedItem Wrap(Item item)
    {
        conversions++;
        return new(item);
    }

    private static Plan Scalar()
    {
        var line = StructureSchema.Define<Item>("line", b =>
        {
            b.Scalar("UnitPrice", Price);
            b.Scalar("Quantity", x => x.Quantity);
            b.Scalar("Total", x => Price(x) * x.Quantity, contract: new(calculationId: "total/v1"));
            b.Scalar("Tax", x => Price(x) * x.Quantity * 0.1m, contract: new(calculationId: "tax/v1"));
        });
        return Select("scalar", line, line, items => items, Key);
    }

    private static Plan LazyPrice()
    {
        var line = StructureSchema.Define<PricedItem>("line", b =>
        {
            b.Scalar("UnitPrice", x => x.UnitPrice.Value);
            b.Scalar("Quantity", x => x.Item.Quantity);
            b.Scalar("Total", x => x.UnitPrice.Value * x.Item.Quantity, contract: new(calculationId: "total/v1"));
            b.Scalar("Tax", x => x.UnitPrice.Value * x.Item.Quantity * 0.1m, contract: new(calculationId: "tax/v1"));
        });
        // アプリ側の変換は繰り返しを読むときに全件分行う。単価の取得は選んだ明細だけ。
        return Select("lazy", line.MapSource<Item>(Wrap), line,
            items => Array.ConvertAll(items, Wrap), row => Key(row.Item));
    }

    private static Plan Select<T>(string name, StructureSchema<Item> single, StructureSchema<T> line,
        Func<Item[], IReadOnlyList<T>> read, Func<T, int> key)
    {
        var batch = StructureSchema.Define<Item[]>("batch", b => b.Repeat("rows", read, key, line));
        var rows = batch.GetRepeat<T>("rows");
        StructureSchema<Item[]> Pick(StructureElementSelection<Item[], T> row)
            => batch.Select(Fields.Select(id => row.Get(line.GetField<decimal>(id))).ToArray());
        return new(name, single.Select(Fields.Select(id => single.GetField<decimal>(id)).ToArray()),
            Pick(rows.ByKey(0)), Pick(rows.All()));
    }

    private sealed record Pricing(decimal UnitPrice, int Quantity);

    private static Pricing Compute(Item item)
    {
        conversions++;
        return new(Price(item), item.Quantity);
    }

    private static Plan Extend()
    {
        var line = StructureSchema.Define<Item>("line", b => b.Scalar("Quantity", x => x.Quantity));
        var view = StructureSchema.Define<Pricing>("pricing", b =>
        {
            b.Scalar("UnitPrice", x => x.UnitPrice);
            b.Scalar("Total", x => x.UnitPrice * x.Quantity, contract: new(calculationId: "total/v1"));
            b.Scalar("Tax", x => x.UnitPrice * x.Quantity * 0.1m, contract: new(calculationId: "tax/v1"));
        });
        var single = line.Extend(view, Compute, out var standalone);
        var batch = StructureSchema.Define<Item[]>("batch", b => b.Repeat("rows", items => items, Key, line));
        var rows = batch.GetRepeat<Item>("rows");
        var quote = batch.Extend(rows, view, Compute, out var pricing);
        var fields = Fields.Select(id => view.GetField<decimal>(id)).ToArray();
        StructureSchema<Item[]> Pick(StructureElementSelection<Item[], Item> row)
            => quote.Select(fields.Select(field => row.Get(pricing.Get(field))).ToArray());
        return new("extend", single.Select(fields.Select(field => standalone.Get(field)).ToArray()),
            Pick(rows.ByKey(0)), Pick(rows.All()));
    }

    internal static void Measure()
    {
        Plan[] plans = [Scalar(), LazyPrice(), Extend()];
        var before = Enumerable.Range(0, Size).Select(i => new Item(i, 100m, 2)).ToArray();
        var sparse = before.Select(x => x with { UnitPrice = x.Id % 64 == 0 ? 110m : 100m }).ToArray();
        var all = before.Select(x => x with { UnitPrice = 110m }).ToArray();
        foreach (var plan in plans)
        {
            if (plan.Single.Read(before[0]).Values.Select(v => v.Value).ToArray() is not [100m, 200m, 20m])
                throw new InvalidOperationException($"{plan.Name} の単価・金額・税額が一致しません。");
            CheckChanges(plan.Name, plan.One.Compare(before, sparse), [0]);
            // 先頭の要素とキー 0 を取り違えても同じ結果になる計測用データを補う。
            var reversed = before.Reverse().ToArray();
            var last = reversed.Select(i => i.Id == 0 ? i with { UnitPrice = 110m }
                : i with { UnitPrice = 50m, Quantity = 3 }).ToArray();
            CheckChanges(plan.Name, plan.One.Compare(reversed, last), [0]);
            CheckChanges(plan.Name, plan.All.Compare(before, sparse), Enumerable.Range(0, 8).Select(i => i * 64));
            CheckChanges(plan.Name, plan.All.Compare(before, all), Enumerable.Range(0, Size));
        }

        Console.WriteLine($"# 単価・金額・税額、一覧 {Size} 件、予熱 3 回、{Rounds} 標本、比率の基準は scalar");
        Console.WriteLine("case\tmethod\titerations\tmedian_us\ttime_ratio\tB/op\talloc_ratio\tkeys\tprices\tconversions\tresult");
        Compare("read", 1024, 1, 320, p => p.Single.Read(before[0]).Values.Sum(v => (decimal)v.Value!));
        Compare("bykey", 16, 2, 3, p => p.One.Compare(before, sparse).Changes.Count());
        Compare("sparse", 3, 2 * Size, 24, p => p.All.Compare(before, sparse).Changes.Count());
        Compare("all", 2, 2 * Size, 3 * Size, p => p.All.Compare(before, all).Changes.Count());

        void Compare(string operation, int iterations, int selected, int expected, Func<Plan, decimal> run)
        {
            var samples = plans.Select(_ => new Sample[Rounds]).ToArray();
            var calls = new (int Keys, int Prices, int Conversions)[plans.Length];
            for (int round = -3; round < Rounds; round++)
            for (int offset = 0; offset < plans.Length; offset++)
            {
                // 三つの方式がそれぞれ先頭、中央、最後になる回数を同じにする。
                int index = (round + plans.Length + offset) % plans.Length;
                var plan = plans[index];
                keys = prices = conversions = 0;
                decimal result = 0;
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < iterations; i++) result += run(plan);
                var elapsed = Stopwatch.GetElapsedTime(start);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;

                int keyCount = operation == "read" ? 0 : 2 * Size;
                int lookups = plan.Name == "scalar" ? 3 * selected : selected;
                int mapped = plan.Name switch { "scalar" => 0, "lazy" => Math.Max(1, keyCount), _ => selected };
                if (result != expected * iterations || keys != keyCount * iterations ||
                    prices != lookups * iterations || conversions != mapped * iterations)
                    throw new InvalidOperationException($"{operation}/{plan.Name} {iterations} 回の合計 " +
                        $"結果={result}、キー={keys}、単価={prices}、変換={conversions}");
                if (round < 0) continue;
                samples[index][round] = new(elapsed.TotalMicroseconds / iterations, bytes / iterations);
                calls[index] = (keys / iterations, prices / iterations, conversions / iterations);
            }

            var times = samples.Select(group => group.Select(s => s.Microseconds).Order().ElementAt(Rounds / 2)).ToArray();
            var memory = samples.Select(group => group.Select(s => s.Bytes).Order().ElementAt(Rounds / 2)).ToArray();
            for (int i = 0; i < plans.Length; i++)
                Console.WriteLine($"{operation}\t{plans[i].Name}\t{iterations}\t{times[i]:F3}\t{times[i] / times[0]:F6}" +
                    $"\t{memory[i]}\t{(double)memory[i] / memory[0]:F6}\t{calls[i].Keys}\t{calls[i].Prices}" +
                    $"\t{calls[i].Conversions}\t{expected}");
        }
    }

    private static void CheckChanges(string name, StructureComparison comparison, IEnumerable<int> keys)
    {
        var pending = keys.SelectMany(key => Fields.Select(id => (key, id))).ToHashSet();
        foreach (var change in comparison.Changes)
        {
            // 型付きの追加だけは計算モデルの名前空間が経路に入る。
            bool validPath = name == "extend"
                ? change.Path is [_, _, { MemberId: "catalog:pricing" }, _]
                : change.Path.Count == 3;
            if (!validPath || change.Kind != StructureChangeKind.Modified ||
                change.Path is not [{ MemberId: "rows" }, { Key: int key }, .., { MemberId: { } id }] ||
                !pending.Remove((key, id)) ||
                (id, change.Before?.Value, change.After?.Value) is not
                    (("UnitPrice", 100m, 110m) or ("Total", 200m, 220m) or ("Tax", 20m, 22m)))
                throw new InvalidOperationException($"想定外の変更です。{change.Path}");
        }
        if (pending.Count != 0) throw new InvalidOperationException($"{pending.Count} 件の変更が不足しています。");
    }
}
