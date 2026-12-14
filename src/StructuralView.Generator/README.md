# StructuralView.Generator

`Immutive.StructuralView` に同梱するソース生成器です。`[GenerateStructureSchema("orders")]` を付けた `Order` 型に、C# 14 の静的拡張プロパティを生成します。モデルの名前空間を `using` で読み込んで使います。`partial` は不要です。

- `Order.StructureSchema` は、注文を読み、比較するための `StructureSchema<Order>` です。
- `Order.StructureFields.Lines.ByKey(7).UnitPrice` で明細 7 の単価を指定します。

`Order.StructureSchema.Read(order)` で一つの注文の値を `StructureTree` として読み取れます。

型名が `StructureFields` や `StructureSchema` の場合や、型・基底型に同名のメンバーがある場合は、生成したクラスの `OrderStructure.Schema` と `OrderStructure.StructureFields` から使います。

同じ型が `Count` と `get_Count` という二つの公開フィールドを持つときは、生成するプロパティのアクセサー名と重なるため、後者を `_get_Count` として公開します。項目 ID は元のままです。
