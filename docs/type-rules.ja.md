# 既存の型に合わせて読み方と比較方法を決める

[English](type-rules.md) ・ [ガイド一覧](README.ja.md)

仕入額は端数まで監査し、販売額はセント単位で比較する例です。どちらも `Money` 型のまま取得します。外部のモデルに手を入れずに規則を指定するときは、Reflection を使う `StructureSchema.From<T>(id, configure)` を選べます。

## 宣言型の既定とメンバーごとの例外

[パッケージを参照するコンソールアプリ](package-usage.ja.md)の `Program.cs` 全体です。取得する項目も C# のメンバーで指定します。下の「独自の状態型」のコードは別のプログラムです。

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using Immutive.StructuralView;

static decimal Cent(Money price) =>
    Math.Round(price.Amount, 2, MidpointRounding.AwayFromZero);

// Round for both equality and hashing so equal prices have equal hashes.
// 等価な価格が同じハッシュ値になるよう、両方でセント単位に丸めます。
var cents = EqualityComparer<Money>.Create(
    (a, b) => Cent(a) == Cent(b), price => Cent(price).GetHashCode());

var audit = StructureSchema.From<Quote>("quote", rules =>
{
    rules.For<Money>().AsScalar().Equality(cents);
    var quote = rules.For<Quote>();
    quote.Member(x => x.Purchase).Equality(EqualityComparer<Money>.Default);
    quote.Member(x => x.Reference).Include();
    quote.Member(x => x.Comment).Ignore();
});

var before = new Quote(new(100.001m), new(100.001m), "Q7", "下書き");
var after = new Quote(new(100.002m), new(100.002m), "Q7", "確定");
var purchase = audit.GetField(x => x.Purchase);
var sale = audit.GetField(x => x.Sale);
var change = audit.Compare(before, after).Changes.Single();
Console.WriteLine(change.Path[0].MemberId);  // purchase

var strict = audit.WithComparer(sale, EqualityComparer<Money>.Default, "exact/v1");
Console.WriteLine(strict.Select(purchase, sale).Compare(before, after).Changes.Count());  // 2
Console.WriteLine(audit.Compare(before, after).Changes.Count());                         // 1

readonly record struct Money(decimal Amount);
sealed record Quote(
    [property: StructureSchemaMemberId("purchase")] Money Purchase,
    Money Sale,
    [property: StructureSchemaIgnore] string Reference,
    string Comment);
```

出力は `purchase`、`2`、`1` の順です。100.001 と 100.002 はセント単位ではどちらも 100.00 です。仕入額だけは丸めずに比較します。販売額も丸めずに比較する `strict` では 2 件、元の `audit` では 1 件の変更になります。丸め方はアプリが `Cent` で指定しています。

`For<Money>()` は宣言型が一致する位置に適用されます。`Member(x => x.Purchase)` は直接のプロパティまたはフィールドを選びます。`GetField(x => x.Purchase)` はモデルに宣言した ID を使うため、表示名や C# の名前を保存済みの ID と取り違えません。途中に別のメンバーや型変換を含む式は拒否します。

構造を展開するかどうかは、次の順に最初に見つかった指定で決まります。

1. `Member` またはその `Elements` の `AsScalar()`・`AsStructure()`
2. メンバーの `[StructureSchemaScalar]`・`[StructureSchemaStructure]`
3. `For<T>()` の `AsScalar()`・`AsStructure()`
4. 型の `[StructureSchemaScalar]`・`[StructureSchemaStructure]`
5. 型から決まる既定の構造

一覧自身への指定と、各要素への指定は別々です。型の属性は要素型にも適用されます。単一値は子を持ちません。構造を展開した位置には、型の単一値用比較器は適用されません。同じ位置に矛盾する指定をした場合や、`int` などの単一値を展開する指定は、入力を読む前に拒否します。

- `Include()` で `[StructureSchemaIgnore]` を解除できます。`Ignore()` で除いた値は選択できません。照合キーに指定したメンバーなら、値から除いても照合には使います。
- ソース生成では属性で構造を指定します。生成するルートにはオブジェクトを使います。手書きの定義では `Scalar`、`Group`、`Repeat` で構造を指定します。
- 生成・手書き・Reflection のどの定義でも、個々の型付き項目に `WithComparer` と `WithFormat` を適用できます。定義を派生させた後で `Select` します。元の定義と、その定義から取ったハンドルの `Info` は変わりません。

## 一覧によって照合や要素の読み方を変える

[一覧の実行例](../tests/TypedPricing/TypeRules.cs)では、同じ `Rate` 型の二つの一覧を一つの定義で扱います。`For<Rate>().KeyMember(x => x.Code)` が型の既定です。

| 一覧 | メンバー側の規則 | 比較結果 |
|---|---|---|
| 現在の価格 | `Member(x => x.Current).Elements<Rate>().AsStructure().KeyBy(x => x.Code + 100)` | 商品 7 をキー 107 で選択。並べ替えと金額の変更を別々に検出 |
| 過去の価格 | `Member(x => x.Previous).Elements<Rate>().AsScalar().Positional().Equality(...)` | 位置を合わせ、商品コードだけで値を比較。金額の違いは対象外 |

`Elements<TElement>()` は要素型が一致する一覧に使います。辞書や集合は固有の照合方法を持つため指定できません。`KeyMember` は直接のメンバー、`KeyBy` は計算した値を使います。[キーは一意で安定した非 null の値](keys.ja.md)にしてください。入力、要素、比較器、取得関数の結果は評価中もその後も不変とし、改訂時は新しい入力を渡します。

## 独自の状態型のまま比較・表示する

別の `Program.cs` で、独自の価格型に数値、代替文字、未着、エラーがある場合を扱います。`WithVariant` で、どの場合に通常の値が得られるかを指定します。比較器と表示書式はそれぞれ別の操作で設定します。

```csharp
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Immutive.StructuralView;

var source = StructureSchema.From<Quote>("prices", r => r.For<Rate>().AsScalar());
var price = source.GetField(x => x.Price);
var prices = source
    .WithVariant(price, x => (x.Status == Status.Amount, x.Amount))
    .WithVariantComparer(price, EqualityComparer<decimal>.Default,
        EqualityComparer<Rate>.Default, "amount-or-status/v1")
    .WithVariantFormat<Rate, decimal>(price,
        (amount, culture) => amount.ToString("F2", culture),
        (other, _) => other.Code);

var info = prices.GetField(x => x.Price).Info;
Console.WriteLine(info.ValueType == typeof(Rate));     // True
Console.WriteLine(info.BasicType == typeof(decimal));  // True
Console.WriteLine(info.IsNumeric);                     // True

var before = new Quote(new(Status.Amount, 100m));
var after = new Quote(new(Status.Text, Code: "100.00"));
var comparison = prices.Select(price).Compare(before, after);
var display = comparison.ForDisplay(new StructureStyle { Culture = CultureInfo.InvariantCulture });
Console.WriteLine(display.Before.Values.Single().Text);  // 100.00
Console.WriteLine(display.After.Values.Single().Text);   // 100.00
Console.WriteLine(comparison.Changes.Single().Kind);     // Modified

enum Status { Amount, Text, Pending, Error }
sealed record Rate(Status Status, decimal Amount = 0m, string? Code = null);
sealed record Quote(Rate Price);
```

数値の 100 と代替文字の「100.00」は、表示すると同じ `100.00` です。通常値から代替文字に変わったので、比較結果は `Modified` になります。

- `WithVariant` だけでは等価性も書式も変わりません。`Read`、選択、比較の値は元の `Rate` です。格納値が null のときは抽出関数を呼びません。基本型が null を許す場合は `(true, null)` で通常値の null を区別できます。
- `WithVariantComparer` は通常値どうしに基本型の比較器、それ以外の状態どうしに元の型の比較器を使います。通常値と他の状態は必ず区別します。`WithVariantFormat` は同じ区分に従って書式を使い分けます。標準の [StructureReportValue](price-recovery.ja.md) には抽出規則があるため `WithVariant` を省略します。
- 選択の保存形式には関数を含めません。再開時は同じ規則を組み立ててから選択を復元します。`Equality` に `policyId` を指定すると、有効な単一値の比較 ID が[定義](restart.ja.md)に残ります。要素をキーで照合する規則の ID は別に扱います。
- `WithContract` で比較 ID を省略すると、現在の比較 ID を保持します。ほかの ID は新しい契約で置き換えます。比較器を変更する場合は `WithComparer` または `WithVariantComparer` に ID も指定してください。この 2 つのメソッドで ID を省略すると、比較 ID は消えます。[更新時の検査](restart.ja.md#更新時に規則と項目-id-を点検する)では、ID と実際の比較結果を両方確かめます。

## 実行して確認する

[型とメンバーの規則](../tests/TypedPricing/TypeRules.cs)と[独自の状態型](../tests/TypedPricing/StatefulPrices.cs)をまとめて検証できます。

```sh
dotnet run --project tests/TypedPricing -c Release -f net10.0
dotnet run --project tests/TypedPricing -c Release -f net11.0
```
