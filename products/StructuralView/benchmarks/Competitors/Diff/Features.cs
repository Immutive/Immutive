using Immutive.StructuralView;
using Differ = ObjectDiff.ObjectDiffer;

namespace Competitors.Diff;

[GenerateStructureSchema("delivery")]
public sealed record Delivery(Address? Destination, Dictionary<string, int?> Charges);
public sealed record Address(int Number);

[GenerateStructureSchema("stock")]
public sealed record Stock(int[,] Quantities);

internal static partial class DiffCases
{
    // 通知の粒度や順序の扱いが異なる。これらの件数は時間の倍率に使わない。
    private static void Features(Method[] methods)
    {
        var single = new Order([new(73, 10)]);
        var modified = new Order([new(73, 20)]);
        var duplicate = new Order([new(73, 10), new(73, 11)]);
        var original = new Order([new(71, 10), new(72, 20), new(73, 30)]);
        var reordered = new Order([new(73, 30), new(71, 10), new(72, 20)]);
        var mixed = new Order([new(73, 31), new(71, 10), new(74, 40)]);
        foreach (var method in methods)
        {
            bool baseline = method.Name is "StructuralView" or "Reflection";
            bool keyed = Matches(method.Read(single, modified), [new(73, 10, 20)]);
            if (baseline && !keyed) throw new InvalidOperationException("単価の変更から明細 ID を取得できません。");
            Bench.Feature("diff-key", method.Name, keyed ? "ID 73 の単価 10→20" : "単価の変更と不一致");
            try
            {
                int count = method.Count(duplicate, modified);
                if (baseline) throw new InvalidOperationException("重複したキーを検出できません。");
                Report("diff-duplicate", method.Name, count);
            }
            catch (ArgumentException error) when (baseline)
            {
                Bench.Feature("diff-duplicate", method.Name, error.GetType().Name);
            }
            catch (ObjectDiff.ObjectDiffException error) when (method.Name == "ObjectDiff.Net")
            {
                Bench.Feature("diff-duplicate", method.Name, error.GetType().Name);
            }
            Report("diff-reorder", method.Name, method.Count(original, reordered), 1);
            Report("diff-mixed", method.Name, method.Count(original, mixed), 4);
            Report("diff-empty", method.Name, method.Count(new([]), single), 1);
        }

        var absent = new Delivery(null, new());
        var missing = new Delivery(null, new() { ["shipping"] = null });
        var zero = new Delivery(null, new() { ["shipping"] = 0 });
        var first = new Delivery(new(1), new());
        var second = new Delivery(new(2), new());
        var delivery = Delivery.StructureSchema;
        Probe("diff-nested", first, second, delivery);
        Probe("diff-parent", absent, second, delivery);
        Probe("diff-missing-null", absent, missing, delivery);
        Probe("diff-null-zero", missing, zero, delivery);
        var stock = new Stock(new[,] { { 1, 2 } });
        Probe("diff-cell", stock, new(new[,] { { 1, 3 } }), Stock.StructureSchema);
        Probe("diff-shape", stock, new(new[,] { { 1 }, { 2 } }), Stock.StructureSchema);
    }

    private static void Probe<T>(string name, T left, T right, StructureSchema<T> schema) where T : class
    {
        var reflection = StructureSchema.From<T>(schema.Id);
        Report(name, "StructuralView", schema.Compare(left, right).Changes.Count());
        Report(name, "Reflection", reflection.Compare(left, right).Changes.Count());
        Report(name, "CompareNETObjects", Full.Compare(left, right).Differences.Count());
        Report(name, "SmartObjectDiffKit", Smart.Compare(left, right).Differences.Count());
        Report(name, "ObjectDiff.Net", Differ.Compare(left, right, Options).Changes.Count());
        Report(name, "aqua-graphcompare", AquaComparer.Compare(left, right).Deltas.Count());
    }

    private static void Report(string test, string method, int count, int expected = 1)
    {
        if (method is "StructuralView" or "Reflection" && count != expected)
            throw new InvalidOperationException($"{test} {method} は {expected} 件の変更を期待しました。実際は {count} 件です。");
        Bench.Feature(test, method, $"{count} 件");
    }
}
