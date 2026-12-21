using Immutive.StructuralView;

// 「送料」を別のグループに移したとき、照合できる候補だけを管理画面に提示する。
// When the shipping fee moves to another group, show only compatible candidates for review.
internal static class MovingField
{
    private sealed record Charges(decimal Fee);
    private sealed record Order(Charges Delivery, Charges Estimate);

    internal static void Check()
    {
        var fee = new StructureFieldContract(unitId: "JPY", meaningId: "delivery-fee");
        var charges = StructureSchema.Define<Charges>("charges", b =>
            b.Scalar("Fee", x => x.Fee, contract: fee));
        var first = StructureSchema.Define<Order>("orders", b =>
            b.Group("Delivery", x => x.Delivery, charges));
        var freshCharges = StructureSchema.Define<Charges>("charges", b =>
            b.Scalar("Fee", x => x.Fee, contract: new("JPY", meaningId: "delivery-fee")));
        var second = StructureSchema.Define<Order>("orders", b =>
            b.Group("Estimate", x => x.Estimate, freshCharges));
        var ambiguous = StructureSchema.Define<Order>("orders", b =>
        {
            b.Group("Delivery", x => x.Delivery, charges);
            b.Group("Estimate", x => x.Estimate, freshCharges);
        });

        var field = first.GetField<decimal>("Delivery", "Fee");
        var saved = first.Select(field).SaveSelection();
        var previous = StructureDefinitionSnapshot.FromJson(first.ExportStructure(t => t.Name).ToJson());
        var changes = previous.Compare(second.ExportStructure(t => t.Name));
        if (second.TryGetField(field.Info.SchemaId, field.Info.Id, out _)
            || changes.Count(c => c.Before?.MeaningId == fee.MeaningId && c.After is null) != 1
            || changes.Count(c => c.After?.MeaningId == fee.MeaningId && c.Before is null) != 1)
            throw new InvalidOperationException("配置が変わった項目を検出できません。");
        try
        {
            _ = second.RestoreSelection(saved);
            throw new InvalidOperationException("保存した選択の参照先が自動で変更されました。");
        }
        catch (StructureSelectionRestoreException failure) when (failure.Errors.Single().FieldId == field.Id) { }

        // この注文は非再帰で、対象の単一値は繰り返しの外にある。
        // This order is nonrecursive and the target scalar lies outside any repeated field.
        static StructureFieldInfo? Candidate(StructureSchema<Order> orders, StructureFieldContract expected)
        {
            var matches = orders.GetDescendants().Where(f => f.ValueType == typeof(decimal)
                && f.Contract == expected && expected.MeaningId is not null).Take(2).ToArray();
            return matches is [var one] ? one : null;
        }
        var target = Candidate(second, fee);
        if (target is null || Candidate(ambiguous, fee) is not null ||
            Candidate(second, new("USD", meaningId: fee.MeaningId)) is not null)
            throw new InvalidOperationException("候補が重複する場合や単位が変わった場合は選び直します。");

        // この移動を確認した後にだけ、別の設定として保存する。
        // Save a separate configuration only after confirming the move.
        var updated = second.Select(second.GetSelection(target)).SaveSelection();
        var order = new Order(new(100m), new(150m));
        if (first.RestoreSelection(saved).Read(order).Values.Single().Value is not 100m ||
            second.RestoreSelection(updated).Read(order).Values.Single().Value is not 150m)
            throw new InvalidOperationException("移行前と移行後の参照先が一致しません。");
    }
}
