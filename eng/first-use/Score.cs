using Immutive.StructuralView;

foreach (int id in new[] { 7, 19 })
{
    var old = new Order([new(id, 100m), new(8, 25m)]);
    var saved = Review.Save(id);
    var schema = Order.StructureSchema;
    var canonical = schema.Select(Order.StructureFields.Lines.ByKey(id).UnitPrice).SaveSelection();
    try
    {
        if (schema.RestoreSelection(saved).SaveSelection() != canonical)
            throw new InvalidOperationException("保存設定が違います。");
    }
    catch (ArgumentException)
    {
        Console.Error.WriteLine("設定を標準の RestoreSelection で復元できません。");
        return 2;
    }
    foreach (var text in new[] { saved, canonical })
    {
        Check(new([new(8, 40m), new(id, 50m)]), 1, 50m, StructureValueStatus.Present);
        Check(new([new(8, 40m), new(id, 100m)]), 0, 100m, StructureValueStatus.Present);
        Check(new([new(id, null)]), 1, null, StructureValueStatus.Present);
        Check(new([new(8, 40m)]), 1, null, StructureValueStatus.Missing);

        void Check(Order next, int count, decimal? price, StructureValueStatus status)
        {
            if (Review.Read(text, old, next) != (count, price, status) ||
                old.Lines is not [{ UnitPrice: 100m }, { Id: 8, UnitPrice: 25m }])
                throw new InvalidOperationException($"明細 {id} の比較を確認してください。");
        }
    }
}
Console.WriteLine("初見の例で単価の変更、変更なし、未入力、欠損と設定の相互復元を確認しました。");
return 0;
