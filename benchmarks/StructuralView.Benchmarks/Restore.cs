using Immutive.StructuralView;

internal static class Restore
{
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
