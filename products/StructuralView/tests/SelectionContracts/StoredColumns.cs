using Immutive.StructuralView;
using OrderExample;

// 注文画面の DB では、明細の指定を 1 行ずつ保存する。明細キーの列は整数。
// Store one line request per database row, with an integer column for the line key.
internal static class StoredColumns
{
    private sealed record Setting(string SchemaId, string RepeatId, string FieldSchemaId, string FieldId, int LineId);

    internal static void Check()
    {
        int reads = 0;
        var line = StructureSchema.Define<Line>("line", b =>
            b.Scalar("Quantity", x => x.Quantity, label: _ => "明細値"));
        StructureSchema<Order> Define(string policy)
        {
            var orders = StructureSchema.Define<Order>("orders", b =>
                b.Repeat("Lines", x => { reads++; return x.Lines; }, x => x.Id, line, policyId: policy));
            return orders.Extend(orders.GetRepeat<Line>("Lines"), "pricing", b =>
                b.Scalar("Price", x => x.UnitPrice, label: _ => "明細値", contract: new(unitId: "JPY")));
        }

        var current = Define("line/v1");
        var scope = current.GetFields().Single(f => f.MemberId == "Lines");
        var element = current.GetFields(scope).Single();
        var fields = current.GetFields(element).ToDictionary(f => (f.SchemaId, f.Id));
        var menu = fields.Values.ToDictionary(f => f.MemberId!);
        var lines = current.GetRepeat<Line>("Lines");
        Setting Choose(StructureFieldInfo field, int id) => new(scope.SchemaId, scope.Id, field.SchemaId, field.Id, id);

        StructureFieldInfo Resolve(Setting saved)
        {
            if (saved.SchemaId != scope.SchemaId || saved.RepeatId != scope.Id ||
                !fields.TryGetValue((saved.FieldSchemaId, saved.FieldId), out var field))
                throw new InvalidDataException("明細と項目を選び直してください。");
            return field;
        }

        // この画面で扱える型と階層は既知。どの明細のどの項目を読むかは実行時に決まる。
        // The types and nesting are known. The user chooses the line and field at runtime.
        StructureSelection<Order> Bind(Setting saved)
        {
            var field = Resolve(saved);
            var row = lines.ByKey(saved.LineId);
            if (field.ValueType == typeof(decimal)) return row.Get(lines.Element.GetField<decimal>(field.MemberId!));
            if (field.ValueType == typeof(int)) return row.Get(lines.Element.GetField<int>(field.MemberId!));
            throw new InvalidDataException("この画面では扱えない型です。");
        }

        StructureSchema<Order> Open(string definition, params Setting[] settings)
        {
            // この画面は定義に変更があれば再確認する。保存した選択の JSON は必要ない。
            // Prompt for review on any definition change. This screen needs no saved selection JSON.
            var previous = StructureDefinitionSnapshot.FromJson(definition);
            if (previous.Compare(current.ExportStructure(t => t.Name)).Count != 0)
                throw new InvalidDataException("保存した定義と現在の定義が異なります。");
            return current.Select(settings.Select(Bind).ToArray());
        }

        string Definition(string policy) => Define(policy).ExportStructure(t => t.Name).ToJson();
        var saved = Definition("line/v1");
        var price = Choose(menu["Price"], 7);
        var quantity = Choose(menu["Quantity"], 7);
        if (!current.TryGetField(price.FieldSchemaId, price.FieldId, out var resolved) ||
            resolved.Contract?.UnitId != "JPY" || current.TryGetField(scope.SchemaId, price.FieldId, out _))
            throw new InvalidOperationException("追加した項目のスキーマ ID を区別できません。");
        var dynamicPrice = current.GetSelection(resolved, StructureElementSelector.ByKey(scope, price.LineId));
        if (current.Select(dynamicPrice).SaveSelection() != current.Select(Bind(price)).SaveSelection())
            throw new InvalidOperationException("追加した項目の選択が一致しません。");
        var retired = price with { FieldId = "retired", LineId = 9 };
        Reject(() => Open(saved, retired, quantity));
        Reject(() => Open(saved, price with { RepeatId = "old-lines" }));
        Reject(() => Open(saved, quantity with { SchemaId = "other" }));
        Reject(() => Open(saved, price with { FieldSchemaId = scope.SchemaId }));
        Reject(() => Open(Definition("line/v2"), price));

        // 利用者が項目とキーを訂正。元の列名や表示名から移動先を推定しない。
        // The user corrects the field and key. Old column names and labels cannot determine the destination.
        var corrected = retired with { FieldId = menu["Price"].Id, LineId = 7 };
        Setting[] requests = [corrected, price with { LineId = 9 }, quantity, quantity with { LineId = 9 }];
        var selected = Open(saved, requests);
        if (reads != 0) throw new InvalidOperationException("設定の点検中に注文を読みました。");

        // 元の設定は指定の位置で特定する。欠損のパスは複数の指定で重なるので索引から除く。
        // Use the selection index to identify the setting. Several missing requests can share one path.
        var comparison = selected.Compare(OrderCase.Before(), OrderCase.After());
        var values = comparison.After.Values.ToArray();
        if (!values.Select(v => v.SelectionIndex).SequenceEqual([0, 1, 2, 3]))
            throw new InvalidOperationException("値の取得元を識別できません。");
        var origins = values.Where(v => v.Status == StructureValueStatus.Present).ToDictionary(v => v.Path, v =>
        {
            var setting = requests[v.SelectionIndex!.Value];
            return (Resolve(setting), setting.LineId);
        });
        var rows = comparison.ForDisplay(new()).After.Values.ToArray();
        var changes = comparison.Changes.ToDictionary(c => origins[c.Path]);
        var unitPrice = (menu["Price"], 7);
        var count = (menu["Quantity"], 7);
        foreach (var row in rows)
        {
            var origin = origins[row.GetSourcePath()];
            if (!current.TryGetField(row, out var fromRow) ||
                !current.TryGetField(changes[origin], out var fromChange) ||
                (fromRow.SchemaId, fromRow.Id) != (origin.Item1.SchemaId, origin.Item1.Id) ||
                (fromChange.SchemaId, fromChange.Id) != (origin.Item1.SchemaId, origin.Item1.Id))
                throw new InvalidOperationException("同名の行を元の項目に対応付けられません。");
        }
        if (rows.Length != 2 || rows[0].Name != rows[1].Name ||
            !rows.Select(r => origins[r.GetSourcePath()]).ToHashSet().SetEquals([unitPrice, count]) ||
            changes[unitPrice] is not { Before.Value: 100m, After.Value: 50m } ||
            changes[count] is not { Before.Value: 1, After.Value: 2 } || reads != 2)
            throw new InvalidOperationException("同じ名前の表示行と変更から明細キーと項目定義を取得できません。");
    }

    private static void Reject(Action open)
    {
        try { open(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("不整合のある設定を受け付けました。");
    }
}
