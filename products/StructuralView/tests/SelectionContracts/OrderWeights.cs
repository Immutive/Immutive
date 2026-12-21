using System.Collections.Immutable;
using System.Globalization;
using Immutive.StructuralView;
using Weight = Immutive.StructuralView.StructureReportValue<double>;

namespace PackingDesk;

[GenerateStructureSchema("packing")]
internal sealed record Order(string Number, ImmutableArray<Line> Lines);
internal sealed record Line(int LineId, int ProductId, Weight Kilograms);

internal static class OrderWeights
{
    internal static void Check()
    {
        var fields = Order.StructureFields;
        var lines = fields.Lines;
        var byProduct = Order.StructureSchema.WithKey(lines.Source, lines.ProductId, policyId: "product");
        StructureSchema<Order> ByLine() =>
            Order.StructureSchema.WithKey(lines.Source, lines.LineId, policyId: "line");

        static StructureDefinitionSnapshot Definition(StructureSchema<Order> schema) =>
            schema.ExportStructure(t => t == typeof(Weight) ? "report/double" : t.Name);

        (string Definition, string Selection) Save(StructureSchema<Order> schema, int first, int second)
        {
            var rows = schema.GetRepeat(lines.Source);
            var screen = schema.Select(rows.ByKey(first).Get(lines.Kilograms), fields.Number,
                rows.ByKey(second).Get(lines.Kilograms));
            return (Definition(schema).ToJson(), screen.SaveSelection());
        }

        // A product can now span several lines. Its old key may identify a different line.
        // 同じ商品を複数の明細に分けると、以前の商品番号で別の明細を指すおそれがある。
        var original = new Order("A12", [
            new(7, 8, new Weight.Text("1.50")), new(8, 7, new Weight.Unavailable("NA"))]);
        var archive = Save(byProduct, 7, 8);
        var current = ByLine();
        var changes = StructureDefinitionSnapshot.FromJson(archive.Definition).Compare(Definition(current));
        if (changes is not [{ Kind: StructureDefinitionChangeKind.Modified,
                Before.KeyPolicyId: "product", After.KeyPolicyId: "line" }])
            throw new InvalidOperationException("明細の照合規則の変更を検出できません。");
        try
        {
            current.RestoreSelection(archive.Selection);
            throw new InvalidOperationException("商品番号を明細番号として復元しました。");
        }
        catch (StructureSelectionRestoreException e) when (e.Errors is [{ SelectionIndex: 0 }, { SelectionIndex: 2 }]) { }

        // Confirm product 7 on line 8 and product 8 on line 7, then reopen the new settings.
        // 商品 7 は明細 8、商品 8 は明細 7 と確認し、選び直した設定を再起動後に復元する。
        var saved = Save(current, 8, 7);
        var reopened = ByLine();
        if (StructureDefinitionSnapshot.FromJson(saved.Definition).Compare(Definition(reopened)).Count != 0)
            throw new InvalidOperationException("保存し直した定義が一致しません。");
        var screen = reopened.RestoreSelection(saved.Selection);
        var first = screen.Read(original);
        var weighed = original with
        {
            Lines = [original.Lines[1] with { Kilograms = new Weight.Error("NA", "scale offline") },
                original.Lines[0] with { Kilograms = new Weight.Value(1.5) }]
        };
        var second = screen.Read(weighed);
        var style = new StructureStyle { Culture = CultureInfo.InvariantCulture, NumberFormat = "F2" };
        var comparison = screen.CompareTrees(first, second).ForDisplay(style);

        // Both values still look the same, but their states changed independently of the reorder.
        // 表示はどちらも同じまま。並べ替えと別に、二つの重量の状態が変わった。
        if (comparison.ChangeCount != 3 ||
            comparison.Changes.Single(c => c.Change.Kind == StructureChangeKind.Reordered).Change is not
                { BeforeOrder: [7, 8], AfterOrder: [8, 7] } ||
            comparison.Changes.Single(c => c.Change.Path is [_, { Key: 8 }, _]) is not
                { Before.Text: "NA", After: { Text: "NA", HasDisplayCollision: true },
                    Change.Before.Value: Weight.Unavailable, Change.After.Value: Weight.Error } ||
            comparison.Changes.Single(c => c.Change.Path is [_, { Key: 7 }, _]) is not
                { Before.Text: "1.50", After: { Text: "1.50", HasDisplayCollision: true },
                    Change.Before.Value: Weight.Text, Change.After.Value: Weight.Value { Data: 1.5 } })
            throw new InvalidOperationException("表示が同じ重量の変更と明細の移動を区別できません。");

        // The new line for product 7 must stay outside the saved selection.
        // 商品 7 の明細を追加しても、保存した選択にその重量を含めない。
        var corrected = weighed with
        {
            Lines = [new(9, 7, new Weight.Value(10)),
                weighed.Lines[0] with { Kilograms = new Weight.Value(2.75) }, weighed.Lines[1]]
        };
        var recovery = screen.CompareTrees(second, screen.Read(corrected));
        if (recovery.Changes.Single() is not { Kind: StructureChangeKind.Modified,
                Path: [_, { Key: 8 }, { MemberId: "Kilograms" }],
                Before.Value: Weight.Error { Detail: "scale offline" }, After.Value: Weight.Value { Data: 2.75 } } ||
            recovery.After.Values.ToArray() is not [{ SelectionIndex: 0, Value: Weight.Value { Data: 2.75 } },
                { SelectionIndex: 1, Value: "A12" }, { SelectionIndex: 2, Value: Weight.Value { Data: 1.5 } }])
            throw new InvalidOperationException("同じ商品の追加後、再計量した重量か指定順が異なります。");

        var previous = byProduct.RestoreSelection(archive.Selection).Read(original);
        if (first.Values.Concat(second.Values).Any(v => v.Status != StructureValueStatus.Present) ||
            !first.Values.Select(v => v.Value).SequenceEqual(previous.Values.Select(v => v.Value)))
            throw new InvalidOperationException("移行前の設定で取得した重量と一致しません。");

        UseCase.Verified(47);
    }
}
