# StructuralView 利用ガイド

**Define once. View anywhere.**

[English](README.md) ・ [概要とインストール](overview.ja.md) ・ [公式サイト](https://immutive.github.io/StructuralView/ja/) ・ [オンラインガイド](https://immutive.github.io/StructuralView/ja/docs/)

注文の構造をツリーとして定義します。どの明細を同じものとみなすかを一度決めれば、変更点をツリー、表、レポートのどれで見せるときにも同じ規則を使えます。行と列は表を出力するときに決めます。[設計と理由](design.ja.md)

**公開版 v0.3.0**　[インストール](overview.ja.md#公開版を追加する) ・ [v0.3.0 のガイド一覧](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/README.ja.md) ・ [v0.2.0 から更新する](compatibility.ja.md) ・ [v0.1.0 から更新する](upgrade-0.2.ja.md)

以下は **開発版 `0.4.0-alpha.1`** のガイドです。パッケージには本体と C# 14 用のソース生成器が入っています。

- **初めて試す方へ**　[Playground](https://immutive.github.io/StructuralView/ja/playground/) で明細 7 の単価が 100 から 50 に変わる様子を確認できます。[コンソールアプリの例](package-usage.ja.md)では、明細を並べ替えた後も ID で追跡する方法を試せます。
- **動かしながら試す方へ**　[利用場面別の実行例](use-cases.ja.md)で入力を変えたり、設定の移行や出荷準備などの[実務に沿った例](workflows.ja.md)を実行したりできます。
- **アプリに導入する方へ**　[目的別のガイド](#やりたいことから探す)や[公開型の一覧](public-types.ja.md)から使いたい API を探せます。
- **動作や性能の根拠を知りたい方へ**　[利用場面ごとのテスト](use-cases.ja.md)と[検証手順や計測結果、検証の範囲](#動作の根拠を調べる)を確認できます。

## 最初に決めること

1. **どんなデータを渡すか。** 入力は子やコレクションまで不変かつ非循環とします。更新時は新しい値を作ります。[変更のない枝を共有する例](../tests/ChangeReuse/ImmutableInputs.cs)
2. **どの項目を選ぶか。** スキーマは単一値、グループ、繰り返しからなる論理ツリーです。注文がまだなくても、明細の単価を選択できます。[選択の図](order-view.ja.svg) ・ [設計と理由](design.ja.md)
3. **同じ明細をどう見分けるか。** 順番が変わる明細には一意なキーを使い、位置に意味がある配列には添字を使います。[照合キー](keys.ja.md) ・ [配列の金額](sequences.ja.md)
4. **結果をどう使うか。** 一つの入力なら `Read`、変更前後なら `Compare` を使います。比較結果には左右のツリーが含まれます。[項目の選択と取得](selection.ja.md) ・ [自作のツリー表示](tree.ja.md)

## やりたいことから探す

| 操作 | 手順と実行例 |
|---|---|
| モデルを定義する | [生成・手書き・Reflection の選び方](views.ja.md) ・ [モデルと利用側を分ける](../skills/structuralview/SKILL.ja.md) ・ [生成器の診断](../src/StructuralView.Generator/README.ja.md) |
| 既存モデルに合わせる | [型、共有定義、配置ごとに規則を指定する](type-rules.ja.md) ・ [入れ子、矩形配列、タプル、再帰](generated-shapes.ja.md) |
| 計算項目を足す | [型付きの拡張](extensions.ja.md) ・ [部品と作業に計算モデルをまとめて追加する](bulk-pricing.ja.md) ・ [同じ単価を再利用する](../examples/ViewComposition/PricedLine.cs) |
| 明細を絞り込む | [別の一覧の項目を混ぜない条件指定](filters.ja.md) ・ [表示文字列による絞り込み](display.ja.md) |
| 読み取った値を解釈する | [欠損と null の違い](../examples/OrderReview/Adjustments.cs) ・ [エラーから回復した商品だけを見つける](price-recovery.ja.md) |
| 同じ比較を別の形で表示する | [ラベルと数値書式](display-defaults.ja.md) ・ [辞書のキーと値](collection-display.ja.md) ・ [表の順序と展開](rendering.ja.md) |
| 選択を保存して次回も使う | [再起動時の復元](restart.ja.md) ・ [親が変わっても追跡する固定 ID](stable-ids.ja.md) ・ [DB に分けて保存する](selection-parts.ja.md) |
| 特定の API から調べる | [公開型の索引](public-types.ja.md) ・ [利用場面と実行コード](use-cases.ja.md) |

## サンプルを手元で動かす

.NET 10 と 11 の SDK を用意し、[global.json](../global.json) があるリポジトリのルートで実行します。パッケージだけを使う場合は、[新しいアプリの手順](package-usage.ja.md)を使ってください。

| プロジェクト | コードを読むときの着眼点 |
|---|---|
| [OrderReview](../examples/OrderReview/Program.cs) | [モデル](../tests/OrderExample/Order.cs)の明細 7 は数量が倍、単価が半分になります。送料と単価が変わり、小計は変わりません。[8 種類の配置](../examples/OrderReview/OrderLayouts.cs)と[生成結果](../examples/OrderReview/tables.md)を比較できます。 |
| [OrderTree](../examples/OrderTree/Program.cs) | Reflection で定義し、明細からの相対パスで単価を取得します。[期待するツリー](../examples/OrderTree/order.txt)と同じ値が生成版からも得られます。 |
| [ViewComposition](../examples/ViewComposition/Program.cs) | 同じ明細を、位置で追う場合と ID で追う場合の違いを見ます。税額を追加し、単価の取得回数を確かめます。 |

```sh
dotnet run --project examples/OrderReview -c Release -f net10.0 -- artifacts/example
dotnet run --project examples/OrderTree -c Release -f net10.0
dotnet run --project examples/ViewComposition -c Release -f net10.0
```

最初のコマンドは `artifacts/example` の同名ファイルを上書きします。各例で `net11.0` も指定できます。サンプルのコメントは日英併記です。結果のラベルは各例が指定した表示言語に従います。

## 困ったとき

- **生成された項目が見えない。** モデル側のパッケージ参照、C# 14、モデルの名前空間、[診断 ID](../src/StructuralView.Generator/README.ja.md)を確認します。
- **変更が見つからない。** 変更前後で同じインスタンスを書き換えていないか、選択の範囲やキーが正しいか確認します。[取得と比較の仕組み](design.ja.md)
- **保存した選択を復元できない。** 元の設定を残し、項目 ID、階層、照合規則を比較します。[失敗した指定を特定する](keys.ja.md) ・ [設定を再構成する例](../examples/OrderReview/SavedScreens.cs)
- **Native AOT で別のプロジェクトの翻訳が出ない。** 生成または手書きの定義を使い、[翻訳 DLL の組み込み](verification.ja.md)を確認します。

## 動作の根拠を調べる

[検証手順](verification.ja.md) ・ [配布物とソースの照合](distribution.ja.md) ・ [組み合わせの検査](combination-tests.ja.md) ・ [順序と表示の検査](quality.ja.md) ・ [追加の検査と限界](assurance.ja.md) ・ [性能の測定](../benchmarks/README.ja.md)
