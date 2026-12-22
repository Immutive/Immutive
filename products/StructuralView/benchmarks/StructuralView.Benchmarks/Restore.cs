using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Immutive.StructuralView;

internal static class Restore
{
    // Run the same generated client with both libraries. Load only the verified release.
    // 同じ生成コードを両方で実行する。比較対象は照合済みの配布版に限定する。
    internal static void CompareSaving(string package)
    {
        using var input = File.OpenRead(package);
        const string published = "107698e479ab68c46fb9d5afe86185942229d48bbf5e8271ec8d4970a1b54ef5";
        if (Convert.ToHexStringLower(SHA256.HashData(input)) != published)
            throw new InvalidDataException("Expected the v0.3.0 release package.");
        input.Position = 0;
        using var archive = new ZipArchive(input);
        using var dll = archive.GetEntry("lib/net10.0/Immutive.StructuralView.dll")!.Open();
        var context = new AssemblyLoadContext("v0.3.0");
        using var bytes = new MemoryStream();
        dll.CopyTo(bytes);
        bytes.Position = 0;
        var previous = context.LoadFromStream(bytes);
        var client = context.LoadFromAssemblyPath(typeof(Restore).Assembly.Location);
        var prepare = client.GetType(typeof(Restore).FullName!)!.GetMethod(nameof(PrepareSave),
            BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate<Func<int, Assembly, Func<string>>>();
        var run = new Measurements(verify: false);
        Console.WriteLine("case\tmethod\titerations\tmedian_us\tmin_us\tmax_us\ttime_ratio\tB/op\talloc_ratio\tlive_B\tkeys\tprices\tquantities\tequals");
        foreach (var count in new[] { 1, 16, 128 })
        {
            var baseline = prepare(count, previous);
            var current = PrepareSave(count, typeof(StructureSchema).Assembly);
            if (baseline() != current()) throw new InvalidOperationException("Selection JSON differs.");
            run.Pair($"save-{count}", "v0.3.0", () => baseline().Length, long.MaxValue,
                "current", () => current().Length, long.MaxValue, double.PositiveInfinity,
                targetMicroseconds: 35_000);
        }
    }

    private static Func<string> PrepareSave(int count, Assembly expected)
    {
        if (typeof(StructureSchema).Assembly != expected) throw new InvalidOperationException("Unexpected runtime.");
        var order = new Input(300, Pattern.None, keyed: true).Before;
        var rows = order.Items.Where((_, i) => i % 2 == 0).Take(count).ToArray();
        var schema = Order.StructureSchema;
        var selected = schema.Select(rows.Select(i => Order.StructureFields.Items.ByKey(i.Id).UnitPrice).ToArray());
        var reopened = schema.RestoreSelection(selected.SaveSelection());
        if (!reopened.Read(order).Values.Select(v => (decimal)v.Value!).SequenceEqual(rows.Select(i => i.UnitPrice)))
            throw new InvalidOperationException("Wrong price order.");
        return selected.SaveSelection;
    }

    internal static void Measure()
    {
        var schema = Order.StructureSchema;
        var order = new Input(300, Pattern.None, keyed: true).Before;
        var definition = schema.ExportStructure(t => t.Name).ToJson();
        Console.WriteLine("# 単価を指定する明細数を変えて計測。ウォームアップ 3 回と反復数調整、7 標本の中央値");
        Console.WriteLine("method\tcount\titerations\tmedian_us\tB/op");
        foreach (int count in new[] { 1, 16, 128 })
        {
            var rows = order.Items.Where((_, i) => i % 2 == 0).Take(count).ToArray();
            var fields = rows.Select(i => Order.StructureFields.Items.ByKey(i.Id).UnitPrice).ToArray();
            var selected = schema.Select(fields);
            var json = selected.SaveSelection();
            var parts = selected.ExportSelection();
            StructureSchema<Order> Reopen()
            {
                var previous = StructureDefinitionSnapshot.FromJson(definition);
                if (previous.Compare(schema.ExportStructure(t => t.Name)).Count != 0)
                    throw new InvalidOperationException("注文の定義が変わりました。");
                return schema.RestoreSelection(json);
            }
            var reopened = Reopen();
            var loaded = schema.RestoreSelectionParts(parts);
            if (reopened.SaveSelection() != json || loaded.SaveSelection() != json ||
                !reopened.Read(order).Values.Select(v => (decimal)v.Value!).SequenceEqual(rows.Select(i => i.UnitPrice)) ||
                !loaded.Read(order).Values.Select(v => (decimal)v.Value!).SequenceEqual(rows.Select(i => i.UnitPrice)))
                throw new InvalidOperationException("保存した順番で単価を取得できません。");
            Measurements.Measure("select", count, () => schema.Select(fields).IsSelected ? 1 : 0);
            Measurements.Measure("save", count, () => selected.SaveSelection().Length);
            Measurements.Measure("restore", count, () => schema.RestoreSelection(json).IsSelected ? 1 : 0);
            Measurements.Measure("export-parts", count, () => selected.ExportSelection().Fields.Count);
            Measurements.Measure("restore-parts", count, () => schema.RestoreSelectionParts(parts).IsSelected ? 1 : 0);
            Measurements.Measure("read", count, () => reopened.Read(order).Values.Count(v => v.Value is decimal));
            Measurements.Measure("verify+restore", count, () => Reopen().IsSelected ? 1 : 0);
        }
    }
}
