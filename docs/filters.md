# 明細の商品のコードで絞る

今回の明細と前回の明細が同じ型でも、どちらの明細に対する条件かを生成した型で区別できます。次の例は、今回の商品 A の単価 5 と、前回のうち単価が 10 を超える明細の単価 50 を出力します。

```csharp
using Immutive.StructuralView;

var order = new Order([new(5, new("A")), new(8, new("B"))], [new(50, new("Z"))]);
var fields = Order.StructureFields;
var lines = fields.Lines;
var item = lines.Where(lines.Product.Code, code => code == "A").Price;

StructureField<Line, int> price = lines.Price;
var previous = fields.Previous.Source.Where(price, value => value > 10).Get(price);
var selected = Order.StructureSchema.Select(item, previous);
foreach (var value in selected.Read(order).Values)
    Console.WriteLine(value.Value);

[GenerateStructureSchema("order")]
public sealed record Order(Line[] Lines, Line[] Previous);
public sealed record Line(int Price, Product Product);
public sealed record Product([property: StructureSchemaMemberId("sku")] string Code);
```

- `lines.Product.Code` でグループ内の項目まで指定できます。メンバー ID が `sku` でも C# のプロパティ名を使います。`WhereDisplayValue` にも同じ指定を渡せます。
- `lines.Where(fields.Previous.Price, value => value < 6)` はコンパイルできません。同じ条件で二つの一覧を絞るときも、原則としてそれぞれの一覧の項目を渡します。
- 上の変数 `price` のように、あえて共通の項目定義として扱う場合は、`Source` で `StructureRepeat<Order, Line>` を取り出します。取得する値は `Source` を指定した一覧の値です。別の定義から来た項目は実行時に拒否します。
- さらに一覧の内側を調べるときは、外側の要素の範囲を先に指定して、内側の一覧にその一覧の条件を適用します。条件の型が区別するのは一覧までの定義上の経路です。実際に選んだキーや添字は含みません。

[別アセンブリからの正しい使い方と誤用を両方検査する例](../tests/StructuralView.GeneratorTests/ConditionContracts.cs)では、再帰する明細の子や別のグループにある一覧の指定も確認しています。
