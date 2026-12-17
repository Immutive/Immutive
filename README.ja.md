# StructuralView

**Define once. View anywhere.**

[English](README.md) ・ [公式サイト](https://immutive.github.io/StructuralView/ja/) ・ [オンラインガイド](https://immutive.github.io/StructuralView/ja/docs/) ・ [開発状況](https://github.com/Immutive/StructuralView/issues/16)

StructuralView は .NET のオブジェクトから必要な項目を選び、値を読み取って比較するライブラリです。注文の構造を一度定義すれば、明細の順番が変わっても ID で追跡できます。同じ比較結果から、日本語の Markdown と英語の HTML を作れます。

[Playground](https://immutive.github.io/StructuralView/ja/playground/) でツリーと表を切り替えてみてください。明細 7 は単価が 100 から 50 に下がり、数量が 2 倍になるので、小計は 100 のままです。

<details>
<summary>12 秒の操作例を見る</summary>

![単価を編集し、数量を選択。英語のツリーと Markdown に切り替える操作例](site/assets/media/playground.ja.gif)

</details>

[サイトを手元で動かす](site/README.ja.md) ・ [実行例](examples/OrderReview/Program.cs) ・ [リポジトリ内の利用ガイド](docs/README.ja.md)

**入力は不変かつ非循環とします。** 訂正するときは新しい注文を作ります。子やコレクションも含め、変更のない部分はそのまま共有できます。値の取得や比較には、同じ入力で結果が変わらず、副作用のない関数を使います。[設計の理由](docs/design.ja.md) ・ [注文を改訂する例](tests/ChangeReuse/ImmutableInputs.cs)

## プロジェクトに追加する

公開版 **v0.3.0** には .NET 10 または 11 の SDK を使います。初めて試す場合は、[v0.3.0 の実行例](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/package-usage.ja.md)に沿ってモデルから実行結果まで確認できます。

このブランチでは **`0.4.0-alpha.1`** を開発しています。[ソースからパッケージを作る手順](#ソースからパッケージを作る)と[開発版の導入例](docs/package-usage.ja.md)を参照してください。

### 公開版を追加する

[GitHub Releases の v0.3.0](https://github.com/Immutive/StructuralView/releases/tag/v0.3.0) から `Immutive.StructuralView.0.3.0.nupkg` をダウンロードします。プロジェクト直下の `packages` フォルダーに展開せずに置き、プロジェクトのディレクトリで次を実行します。

```sh
dotnet package add Immutive.StructuralView --version 0.3.0 --source ./packages
```

このコマンドではローカルフォルダーだけからパッケージを復元します。他の配布元も必要な場合は、`NuGet.Config` の既存のソースにこのフォルダーを追加し、`--source ./packages` を省いてください。

**v0.2.0 から更新するときは、モデルと利用側の両方を再ビルドしてください。** 本体と生成器のアセンブリ名が変わりました。[変更点と移行手順](docs/compatibility.ja.md) ・ [v0.1.0 からの更新](docs/upgrade-0.2.ja.md)

本体と C# 14 用のソース生成器は、それぞれの DLL にデバッグ情報を埋め込んでいます。デバッガーで Source Link を有効にすると、ビルド元のコミットにあるソースを参照できます。[配布物の確認](docs/distribution.ja.md)

## 注文のどこが変わったか

[注文と変更前後のデータ](tests/OrderExample/Order.cs)で、送料と明細 7 の単価・小計を比較します。単価が半分になり、数量が倍になったので、小計は変わりません。明細 8 は選択範囲外です。

| 項目 | 変更前 | 変更後 | 判定 |
|---|---:|---:|---|
| 送料 | 1,200.00 | 1,500.50 | 変更 |
| 明細 7 の単価 | 100 | 50 | 変更 |
| 明細 7 の小計 | 100 × 1 | 50 × 2 | どちらも 100 |

### 比較する項目を決める

![注文の定義から明細 7 の単価を選ぶと、Read は 50 を含むツリーを返し、Compare は 100 から 50 への変更を示す](docs/order-view.ja.svg)

スキーマは単一値・グループ・繰り返しからなる**論理ツリー**です。明細が空でも項目を選べます。行や列の配置は表を出力するときに決めます。[定義と値のツリーの違い](docs/views.ja.md)

[この例の全体](examples/OrderReview/Program.cs)では、`Order` に `[GenerateStructureSchema("orders")]`、明細の `Id` に `[StructureSchemaKey]` を付けています。C# 14 の静的拡張プロパティを使うため `partial` は不要です。別のプロジェクトで使うときは、[モデルの名前空間も読み込みます](skills/structuralview/SKILL.ja.md)。

```csharp
var before = OrderCase.Before();
var after = OrderCase.After();

var schema = Order.StructureSchema;
var fields = Order.StructureFields;
// Follow line 7 by ID even if it moves to a different position.
// 明細が移動しても ID 7 の単価と小計を追跡する。
var line = fields.Lines.ByKey(7);
var selected = schema.Select(fields.Shipping.Cost, line.UnitPrice, line.Subtotal);

// These are two independent examples. After a comparison, use comparison.After to read the new values.
// 単独の読み取りと比較を両方試す。比較済みなら comparison.After から同じ値を読める。
StructureTree tree = selected.Read(after);
var comparison = selected.Compare(before, after);
```

`Order.StructureFields` は型付きの選択に使います。`ByKey(7)` を `All()` に変えると全明細が対象です。位置で照合する一覧では `ByIndex(0)` が先頭です。[選択の使い分け](docs/selection.ja.md)

### 注文を一つ読む

`tree.Root` から配送と明細の枝をたどれます。`tree.Values` は選択順に送料 1,500.50、単価 50、小計 100 を返します。

### 二つの注文を比べる

`comparison.Changes` は単価と送料の変更 2 件を返します。左右の値には `comparison.Before` と `comparison.After` を使います。読み取り済みのツリー同士は、同じスキーマの `CompareTrees` に渡せます。[条件から外れた単価も調べる例](docs/selection.ja.md#先に読んだ注文と比較する)

## 同じ変更を日本語と英語で表示する

```csharp
var ja = CultureInfo.GetCultureInfo("ja-JP");
var en = CultureInfo.GetCultureInfo("en-US");
var japanese = new StructureStyle { UICulture = ja, Culture = ja, PathSeparator = "・" };
var english = new StructureStyle { UICulture = en, Culture = en };
var markdown = comparison.RenderMarkdown(japanese);
var html = comparison.RenderHtml(english);
```

| 項目 | 変更前 | 変更後 | 差分 |
| --- | --- | --- | --- |
| 明細 | *グループ* | *グループ* | 変更なし |
| 明細・7 | *グループ* | *グループ* | 変更なし |
| 明細・7・単価 | 100 | 50 | 変更 |
| 配送 | *グループ* | *グループ* | 変更なし |
| 配送・送料 | 1,200.00 | 1,500.50 | 変更 |

<details>
<summary>同じ比較を英語の HTML で見る</summary>

<table><thead><tr><th scope="col">Item</th><th scope="col">Before</th><th scope="col">After</th><th scope="col">Change</th></tr></thead><tbody>
<tr><th scope="row">Lines</th><td><em>Group</em></td><td><em>Group</em></td><td>Unchanged</td></tr>
<tr><th scope="row">Lines / 7</th><td><em>Group</em></td><td><em>Group</em></td><td>Unchanged</td></tr>
<tr><th scope="row">Lines / 7 / Unit price</th><td>100</td><td>50</td><td>Modified</td></tr>
<tr><th scope="row">Delivery</th><td><em>Group</em></td><td><em>Group</em></td><td>Unchanged</td></tr>
<tr><th scope="row">Delivery / Shipping fee</th><td>1,200.00</td><td>1,500.50</td><td>Modified</td></tr>
</tbody></table>

</details>

グループの「変更なし」は、そのグループ自体に追加・削除や並べ替えがなかったことを表します。子の値の変更は子の行で確認できます。[英語の HTML](examples/OrderReview/order.html) ・ [ツリーと表の 8 通りの表示例](examples/OrderReview/tables.md) ・ [表の配置を指定する](docs/rendering.ja.md)

### 表示言語と数値書式を別々に選ぶ

モデルの `Display` で名前のリソースを指定し、`DisplayFormat` で送料を小数点以下 2 桁にそろえます。`UICulture` は表示言語、`Culture` は数値書式を決めます。

| 表示言語 | 数値書式 | 項目 | 変更前 | 変更後 |
|---|---|---|---:|---:|
| ja-JP | ja-JP | 配送・送料 | 1,200.00 | 1,500.50 |
| en-US | en-US | Delivery / Shipping fee | 1,200.00 | 1,500.50 |
| ja-JP | de-DE | 配送・送料 | 1.200,00 | 1.500,50 |

## 用途別の実行例

[ガイド一覧](docs/README.ja.md)から、[辞書と集合](docs/keys.ja.md)、[型付きの計算](docs/bulk-pricing.ja.md)、[画面の保存と復元](docs/restart.ja.md)、[表示の変更](docs/display.ja.md)などを選べます。[公開型から探す](docs/public-types.ja.md) ・ [利用場面と回帰テスト](docs/use-cases.ja.md)

## バージョンと互換性

v0 系では公開 API や動作を変更することがあります。版を固定し、[更新時の確認事項](docs/compatibility.ja.md)を参照してください。保存した選択を復元する前にキーや照合規則の意味が同じか確認します。形式 1 の `ByKey` と `All` は選び直す必要があります。[復元の条件](docs/keys.ja.md#保存した選択を復元する)

v0.2.0 を引き続き使う場合は、[配布ファイル](https://github.com/Immutive/StructuralView/releases/tag/v0.2.0)と[当時の導入手順](https://github.com/Immutive/StructuralView/blob/v0.2.0/README.md)を参照してください。

## ソースからパッケージを作る

[global.json](global.json) に合う SDK を使い、リポジトリのルートで次を実行します。このブランチでは `artifacts/packages` に `Immutive.StructuralView.0.4.0-alpha.1.nupkg` を出力します。

```sh
dotnet pack src/StructuralView -c Release -o artifacts/packages
```

## 手元で動かす

.NET 10 と 11 の SDK をインストールし、リポジトリのルートで実行します。

```sh
dotnet run --project examples/OrderReview -c Release -f net10.0 -- artifacts/example
```

`artifacts/example` に `order.md`、`order.html`、`tables.md`、`tables.html` が出力されます。同名ファイルは上書きされます。[検証手順](docs/verification.ja.md) ・ [性能の測定](benchmarks/README.ja.md)

## ライセンス

[MIT License](LICENSE)　Copyright (c) 2026 Immutive
