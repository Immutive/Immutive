# 注文の明細に計算用の型を組み合わせる

[English](extensions.md) ・ [ガイド一覧](README.ja.md)

注文と明細のモデルを変えずに、小計と税込額を見積書に追加します。[実行プロジェクト](../tests/TypedPricing/Program.cs) と同じ定義です。[パッケージを追加したコンソールアプリ](package-usage.ja.md)の `Program.cs` に、次の二つのコードを上から順に貼り付けてください。別のグループの中の値を選ぶ場合は [TypedViews.cs](../tests/TypedPricing/TypedViews.cs) も参照してください。

```csharp
using Immutive.StructuralView;

var lines = Order.StructureFields.Lines;
var calls = 0;
var quote = Order.StructureSchema.Extend(lines.Source, Pricing.StructureSchema,
    line => { calls++; return new Pricing(line); }, out var pricing);
var line7 = lines.ByKey(7);
var subtotal = pricing.Get(Pricing.StructureFields.Subtotal);
var total = pricing.Get(Pricing.StructureFields.Total);
var selected = quote.Select(line7.Quantity, line7.Get(subtotal), line7.Get(total));
var before = new Order([new(7, 2, 100m), new(8, 1, 20m)]);
var after = new Order([new(8, 1, 20m), new(7, 3, 100m)]);
_ = quote.Select(line7.Quantity).Read(before).Values.Single().Value;
if (calls != 0) throw new Exception("Unexpected calculation");
var changes = quote.RestoreSelection(selected.SaveSelection()).Compare(before, after).Changes.ToArray();
foreach (var change in changes) Console.WriteLine($"{change.Before!.Value} → {change.After!.Value}");
if (changes.Length != 3 || calls != 2) throw new Exception($"Count {changes.Length}, calls {calls}");
```

同じファイルの末尾にモデルを宣言します。

```csharp
[GenerateStructureSchema("orders")]
public sealed record Order(Line[] Lines);
public sealed record Line([property: StructureSchemaKey] int Id, int Quantity, decimal UnitPrice);
[GenerateStructureSchema("pricing")]
public sealed class Pricing(Line line)
{
    public decimal Subtotal => line.Quantity * line.UnitPrice;
    public decimal Total => Subtotal * 1.1m;
}
```

数量が 2 から 3、小計が 200 から 300、税込額が 220 から 330 に変わります。配列の順序が変わってもキー 7 を追跡します。数量だけを取得するときには変換を実行しません。小計と税込額を比較するときは同じ側の同じ要素で一つの計算モデルを共有します。`calls` は変換回数を確かめるための変数です。比較では変更前と変更後に 1 回ずつ、合計 2 回変換します。`Total` から再び `Subtotal` を呼ぶと、掛け算はもう一度行います。高価な処理の結果を再利用するには、[単価を一度だけ取得する例](views.ja.md#単価を一度だけ取得して金額と税額に使う)のように計算モデル側で共有してください。

## 二つの Get が決めること

- `pricing.Get(Pricing.StructureFields.Total)` は、今回追加した計算モデルの税込額を指定します。
- `line7.Get(total)` は、その税込額を読み取る明細を ID 7 に絞ります。

保存した選択には変換関数が入りません。再起動後は注文に同じ計算モデルと変換を追加し、`quote.RestoreSelection` で復元します。[再起動と移行](restart.ja.md)

## 追加先と入力の選び方

| 目的 | 操作 | 計算への入力 |
|---|---|---|
| 単独の明細に料金を追加 | `Extend(view, map, out var fields)` | ルート |
| 繰り返しの外にある注文の配送設定だけに追加 | `Extend(group, view, map, out var fields)` | 注文。配送設定が null なら実行しない |
| 全明細に小計と税込額を追加 | `Extend(repeat, view, map, out var fields)` | 個々の明細 |
| すべての住所に送料を追加 | `ExtendAll<Address>("shipping", b => …)` | 各住所 |
| 同じ住所定義を共有する配送先と請求先だけに追加 | `ExtendShared(address, "shipping", b => …)` | 対象の住所 |
| 部品と作業の両方に小計と税込額を追加 | `ExtendAll(view, (Charge c) => Calculate(c), out var fields)` | 個々の部品や作業 |
| 同じ定義の部品と作業だけに小計と税込額を追加 | `ExtendShared(shared, view, Calculate, out var fields)` | その定義を使う部品や作業 |
| 自己参照する部品の親だけに追加し、定義も再利用 | `ExtendRoot(b => …)` | 親部品 |

計算モデルには生成・手書き・Reflection の再利用可能なオブジェクト定義を指定します。選択済みの定義は渡せません。追加先で項目 ID や追加の ID が重複すると拒否されます。`Without` で除いた項目の ID も[一括追加では再利用できません](../tests/ExtensionScopes/Boundaries.cs)。型付き項目は同じモデルでも別の変換で追加した項目と混在できません。`fields.Get` で計算モデルの直下や子グループ内の単一値を選べます。計算モデル内の繰り返しを経由する指定は、`All()` で全件を選ぶ場合も対象外です。

[孫部品にだけ計算を加える例](../tests/ExtensionScopes/Program.cs)では、追加先を `children.All().Repeat(nested)` とし、すべての親を対象にします。`Extend` の段階で外側の一覧を特定のキーや位置に絞ると拒否されます。明細 7 のように個別の要素を選ぶのは、定義を完成させてからです。

`ExtendAll` と `ExtendShared` には、単一値を一つずつ登録する方法と、[単一値をまとめた計算モデルを指定する方法](bulk-pricing.ja.md)があります。計算モデルにグループや繰り返しを含む場合は、追加先ごとに `Extend` を使います。型指定では元の宣言型を使い、共有指定では配置した定義の実体を使います。同じ ID・内容でも別々に作った定義は区別します。自己参照は対象に含み、別の ID で合成した追加先には広げません。識別子は追加の宣言ごとに決め、同じ宣言の単位や比較規則は全配置で共有します。

[住所と部品の例](../tests/ExtensionScopes/Program.cs)では、同じ型を使う 3 か所、同じ定義を共有する 2 か所、個別指定した 1 か所の違いを確認できます。一括追加の戻り値を使って要素を選ぶ例も含みます。追加の定義は入力を読む前に完成させ、最後に `Select` で位置を選びます。

```sh
dotnet run --project tests/TypedPricing -c Release -f net10.0
dotnet run --project tests/ExtensionScopes -c Release -f net10.0
```
