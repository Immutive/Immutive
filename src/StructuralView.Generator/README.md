# Immutive.StructuralView.Generator

`Immutive.StructuralView` に同梱するソース生成器です。`[GenerateStructureSchema("orders")]` を付けた `Order` 型に、C# 14 の静的拡張プロパティを生成します。モデルの名前空間を `using` で読み込んで使います。`partial` は不要です。

- `Order.StructureSchema` は、注文を読み、比較するための `StructureSchema<Order>` です。
- `Order.StructureFields.Lines.ByKey(7).UnitPrice` で明細 7 の単価を指定します。
- `Dictionary<string, decimal>` の価格表では `Stock.StructureFields.Prices.ByKey("A")` で商品 A の価格を選べます。`HashSet<string>` の出荷対象には `Stock.StructureFields.Codes.All()` を使えます。
- `Dictionary<string, Product>` なら `var products = Stock.StructureFields.Products;` として、`products.ByKey("A").Price` と `products.ByKey("A").Get(products.Price)` は同じ選択です。照合には辞書のキーを使います。`Product` に一覧用の `[StructureSchemaKey]` があっても変わりません。

一覧は `IReadOnlyCollection<T>`、辞書は `IReadOnlyDictionary<TKey, TValue>`、集合は `IReadOnlySet<T>` でも宣言できます。辞書のキーには null 非許容の単一値、値には単一値または null 非許容のオブジェクト、集合の要素には単一値を指定します。辞書や集合を位置で選ぶ `ByIndex` は生成しません。キーの照合規則を取得できる実装を使ってください。

`Order.StructureSchema.Read(order)` で一つの注文の値を `StructureTree` として読み取れます。

型名が `StructureFields` や `StructureSchema` の場合や、型・基底型に同名のメンバーがある場合は、生成したクラスの `OrderStructure.Schema` と `OrderStructure.StructureFields` から使います。

入れ子の型も、外側を含めて `public` または `internal` の非ジェネリック型であれば生成できます。たとえば `Sales.Order` には `Sales.Order.StructureSchema` が使えます。名前が衝突したときは `Sales_OrderStructure.Schema` を使います。

レコードの位置パラメーターには `[property: StructureSchemaKey]` のように指定します。`field:` を使うと属性が非公開の格納先に付くため、公開プロパティに適用されないことを `SVGEN004` で通知します。既定の重大度は情報です。

同じ型が `Count` と `get_Count` という二つの公開フィールドを持つときは、生成するプロパティのアクセサー名と重なるため、後者を `_get_Count` として公開します。項目 ID は元のままです。
