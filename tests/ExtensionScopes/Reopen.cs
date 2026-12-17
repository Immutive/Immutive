using Immutive.StructuralView;

// 保存するのは定義の情報と選択。単価と取得処理はアプリで組み立て直す。
// Save the definition metadata and selection. The app restores the price and its lookup logic.
internal static class Reopen
{
    internal static void Check()
    {
        int reads = 0;
        StructureSchema<Part> Quote(int price, string rule, out StructureAddedField<Part, int> cost)
        {
            var parts = StructureSchema.Define<Part>("parts", b =>
            {
                b.Scalar("Id", p => p.Id);
                b.Scalar("Quantity", p => p.Quantity);
                b.RepeatSelf("Children", p => p.Children, p => p.Id);
            });
            return parts.ExtendAll("pricing", "Cost", (Part p) =>
            {
                reads++;
                return p.Quantity * price;
            }, out cost, contract: new("JPY", rule));
        }

        var original = Quote(100, "price/v1", out var cost);
        var children = original.GetRepeat<Part>("Children");
        var grandchildren = children.Element.GetRepeat<Part>("Children");
        var third = children.ByKey(2).Repeat(grandchildren).ByKey(3);
        var definition = original.ExportStructure(t => t.Name).ToJson();
        var selection = original.Select(third.Get(cost)).SaveSelection();

        var saved = StructureDefinitionSnapshot.FromJson(definition);
        var reopened = Quote(100, "price/v1", out _);
        if (saved.Compare(reopened.ExportStructure(t => t.Name)).Count != 0)
            throw new InvalidOperationException("同じ規則の再構築で定義が変わりました。");
        var restored = reopened.RestoreSelection(selection);
        if (reads != 0) throw new InvalidOperationException("保存または復元で金額を取得しました。");
        var input = new Part(1, 1, [new(2, 2, [new(3, 3, []), new(4, 5, [])])]);
        if (restored.Read(input).Values.Single().Value is not 300 || reads != 1)
            throw new InvalidOperationException("指定した孫部品だけを取得できません。");

        var changed = Quote(120, "price/v2", out _);
        var difference = saved.Compare(changed.ExportStructure(t => t.Name)).Single();
        if (difference is not { Kind: StructureDefinitionChangeKind.Modified, SchemaId: "pricing",
            FieldId: "Cost", Before.CalculationId: "price/v1", After.CalculationId: "price/v2" } || reads != 1)
            throw new InvalidOperationException("再帰する計算規則の変更を一度だけ検出できません。");

        // 互換性を判断した後、選択を引き継ぐ場合は新しい規則が適用される。
        // Once compatibility is established, the restored selection uses the new rules.
        if (changed.RestoreSelection(selection).Read(input).Values.Single().Value is not 360 || reads != 2)
            throw new InvalidOperationException("再登録した金額の規則が適用されません。");
        UseCase.Verified(27);
    }
}
