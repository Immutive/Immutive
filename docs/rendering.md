# 比較表で変更前後の値と追加した明細を表示する

注文を改訂したとき、確認用の一覧では新旧の数量を一つの欄に並べ、印刷用の表では左右の列に分けられます。追加した明細を開く深さと、明細の並び順も指定できます。

## 一つの比較から Markdown と HTML を作る

ライブラリとソース生成器を参照するコンソールアプリで、次のコードを `Program.cs` に保存して実行します。

```csharp
using System;
using System.Globalization;
using Immutive.StructuralView;

var before = new Order([new(7, 1), new(8, 3)]);
var after = new Order([new(8, 5), new(7, 2), new(9, 4)]);
var comparison = Order.StructureSchema.Compare(before, after);

var review = new StructureLayout.Flat(StructureTableShape.Long)
{
    ComparisonOrder = StructureComparisonOrder.Before,
    InlineValues = true,
    ChangedSubtreeDepth = 1
};
var style = new StructureStyle
{
    UICulture = CultureInfo.GetCultureInfo("ja-JP"),
    Layout = review,
    Labels = new StructureLabels { InlineSeparator = "⇒", Change = "判定" }
};
var display = comparison.ForDisplay(style);
Console.WriteLine(display.RenderMarkdown());

var print = review with
{
    ComparisonOrder = StructureComparisonOrder.After,
    InlineValues = false,
    ChangedSubtreeDepth = 0
};
Console.WriteLine(display.RenderHtml(print));

[GenerateStructureSchema("orders")]
public sealed record Order(Line[] Lines);
public sealed record Line([property: StructureSchemaKey] int Id, int Quantity);
```

Markdown では明細 7、8 の順に数量の変更が「1 ⇒ 2」「3 ⇒ 5」と表示されます。明細 9 の数量も確認できます。HTML では変更後の 8、7 の順に数量を別々の列で表示し、明細 9 は追加された位置だけを表示します。どちらも明細 9 の追加は `comparison.Changes` の 1 件です。

## 画面に表示した内容を再利用する

上の例では、`ForDisplay` が表示対象を選び、項目名・表示キー・値・翻訳を確定します。同じ結果から `RenderMarkdown`、`RenderHtml`、`WriteMarkdown`、`WriteHtml` を呼び出せます。入力の取得、値の書式化、リソースの解決をやり直しません。単一のツリーや、比較の `display.Before` と `display.After` も出力できます。比較の片側だけを出力する場合、比較表示に含まれている範囲が対象です。

再出力では `StructureLayout` を指定して、表の形や追加した枝の展開範囲を変えられます。指定しなければ表示時の配置を使います。左右に異なるスタイルを指定した比較では、配置の既定値は変更後の設定です。表全体の見出しと注記には `ComparisonOrder` で優先する側の文言を使います。左右の項目名、値、パスの区切りはそれぞれの表示を保ちます。

言語や表示対象を変えるときは元のツリーや比較に別のスタイルを適用します。画面を作らず一度だけ出力する場合は、元のツリーや比較で `RenderMarkdown(style)` などを直接呼び出せます。

## 配置と展開範囲

`StructureLayout.Tree`、`Flat`、`Grouped` に共通の比較表の設定です。単一入力の出力と、`ForDisplay` で取得する表示ツリーの内容は変わりません。

| 設定 | 指定できる値と既定の動作 |
|---|---|
| `ComparisonOrder` | `After` が既定です。`Before` なら変更前の表示順を優先します。反対側だけの項目は次に対応する項目の直前に置き、対応する項目が続かなければ末尾に置きます。値の表記は常に変更前から変更後の順です。 |
| `InlineValues` | `true` なら `InlineSeparator` を使って同じ欄に表示します。横持ちの `Wide` のみ既定で `true` です。`Wide` で `false` を指定すると各項目を変更前・変更後・判定の 3 列に分けます。 |
| `ChangedSubtreeDepth` | 追加、削除、構造が変わった位置を深さ 0 とします。既定の `0` で折りたたみ、`1` で直下まで、`null` で全体を展開します。負数は指定できません。 |

深さは元の論理ツリーで数えます。たとえば追加した明細の中に配送設定があり、その中に送料があるとき、送料まで表示するには深さ 2 以上が必要です。元の比較から直接出力すると、省略した項目の書式処理は行いません。表示済みの結果から出力する場合は、すでに画面用に書式化した項目のうち出力する範囲を絞ります。

## 表の文言を翻訳する

`StructureLabels` に直接指定した文言が最優先です。未指定の文言には `ResourceResolver` を使えます。たとえばアプリの `ResourceManager` が `resources` なら、`new StructureLabels { ResourceResolver = resources.GetString }` と指定します。キーは `RenderLabels.Item` や `RenderLabels.Added` のように「RenderLabels.」にプロパティ名を続けた文字列で、言語は `UICulture` です。戻り値が null の場合は日本語または英語の既定値を使います。

件数の書式には `{0}` を含めます。`CollapsedEventsFormat` は折りたたみによる省略、`HiddenChangesFormat` は非表示、`PartiallyVisibleChangesFormat` は一部だけ表示、`UnrepresentedChangesFormat` は対応する表示位置がない変更に使います。

左右のパスが異なるとき、`PathTransitionFormat` の `{0}` と `{1}` は変更前の見出しとパス、`{2}` と `{3}` は変更後の見出しとパスです。階層表示やグループ別のパス表で、優先する側に項目がない場合は `OtherPathFormat` の `{0}` に反対側の見出し、`{1}` にパスが入ります。必須の引数を省いた書式は `FormatException` になります。

[表示設定の基本](display.md) ／ [配置・深さ・書式のテスト](../tests/RenderContracts/ComparisonLayout.cs)
