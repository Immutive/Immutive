# StructuralView 利用ガイド

**Define once. View anywhere.**

[English](README.md) ・ [公式サイト](https://immutive.github.io/StructuralView/ja/) ・ [オンラインガイド](https://immutive.github.io/StructuralView/ja/docs/)

- [最初の比較 · v0.4.0](quick-start.ja.md)
- [注文を編集して試す](https://immutive.github.io/StructuralView/ja/playground/)
- [API 名で探す](public-types.ja.md)

このガイドと Playground は **v0.4.0** に対応しています。[パッケージの導入](overview.ja.md#公開版を追加する) ・ [v0.3.0 からの更新](compatibility.ja.md#v030-から更新する) ・ [旧版のガイド](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/README.ja.md)

## どこまで読めばいい？

1. **最初の実行**　[見積もりを読む 3 つの C# 例](first-schema.ja.md) ・ [単価の変化を取り出す](quick-start.ja.md)
2. **基本操作**　[ツリーから項目を選び](concepts.ja.md)、[移動した明細を ID で追います](keys.ja.md)。
3. **実務例**　[帳票の確認](display.ja.md) ・ [金額の計算](bulk-pricing.ja.md) ・ [変更の追跡](workflows.ja.md)
4. **応用**　[設定の保存](restart.ja.md) ・ [スキーマの拡張](extensions.ja.md) ・ [更新時の互換性](compatibility.ja.md)
5. **リファレンス**　[API](public-types.ja.md) ・ [性能測定](../benchmarks/README.ja.md) ・ [検証範囲](verification.ja.md)

## やりたいことから探す

| 目的 | 最初に読むページ |
|---|---|
| 採用を検討する | [スキーマを図で試す](concepts.ja.md) ・ [適用条件・負荷・導入手順](adoption.ja.md) |
| 注文を比較する | [注文の演習](package-usage.ja.md) ・ [コードと結果](overview.ja.md) |
| 移動した明細を追う | [キーと位置の違い](keys.ja.md) ・ [配列](sequences.ja.md) |
| 変更を絞り込む | [項目の選択](selection.ja.md) ・ [一覧の条件](filters.ja.md) ・ [表示だけ隠す](display.ja.md) |
| モデルを定義する | [定義方法の選び方](views.ja.md) ・ [入れ子](generated-shapes.ja.md) ・ [型の規則](type-rules.ja.md) |
| 計算を追加する | [個別の配置](extensions.ja.md) ・ [共通の定義](bulk-pricing.ja.md) ・ [単価の再利用](../examples/ViewComposition/PricedLine.cs) |
| レポートを作る | [配置と出力形式](rendering.ja.md) ・ [翻訳](display-defaults.ja.md) ・ [キーの表示](collection-display.ja.md) |
| 設定を復元する | [再起動後の復元](restart.ja.md) ・ [DB の列](selection-parts.ja.md) ・ [固定 ID](stable-ids.ja.md) |
| 動くコードを探す | [利用場面別の例](use-cases.ja.md) ・ [実務に沿った例](workflows.ja.md) |

## 最初に決めること

1. [不変かつ非循環の入力を用意](../tests/ChangeReuse/ImmutableInputs.cs)します。変更のない枝は共有できます。
2. [ツリーを定義](design.ja.md)します。行や列は表を出力するときに決めます。
3. [項目を選びます](order-view.ja.svg)。同じ明細を追うなら ID、同じ位置を追うなら添字を使います。
4. [一つの入力](tree.ja.md)には `Read`、[変更前後の比較](selection.ja.md)には `Compare` を使います。

## 困ったとき

- **生成した項目が見えない**　[モデル側の参照](../skills/structuralview/SKILL.ja.md)、C# 14、[生成器の診断](../src/StructuralView.Generator/README.ja.md)を確認します。
- **変更が見つからない**　[入力の書き換え](design.ja.md)、[欠損](../examples/OrderReview/Adjustments.cs)、[価格のエラー](price-recovery.ja.md)を確認します。
- **設定を復元できない**　元の設定を残し、[失敗した指定を特定](../examples/OrderReview/SavedScreens.cs)します。
- **旧版を使っている**　[v0.2.0・v0.3.0 からの移行](compatibility.ja.md) ・ [v0.1.0 からの移行](upgrade-0.2.ja.md)

## サンプルを手元で動かす

<details>
<summary>.NET 10・11 用のソースと実行コマンド</summary>

両方の SDK を用意し、[global.json](../global.json) があるディレクトリで実行します。最初のコマンドは `artifacts/example` の同名ファイルを上書きします。各例で `net11.0` も指定できます。

- [OrderReview](../examples/OrderReview/Program.cs) ・ [入力](../tests/OrderExample/Order.cs) ・ [配置](../examples/OrderReview/OrderLayouts.cs) ・ [表](../examples/OrderReview/tables.md)
- [OrderTree](../examples/OrderTree/Program.cs) ・ [期待するツリー](../examples/OrderTree/order.txt)
- [ViewComposition](../examples/ViewComposition/Program.cs)

```sh
dotnet run --project examples/OrderReview -c Release -f net10.0 -- artifacts/example
dotnet run --project examples/OrderTree -c Release -f net10.0
dotnet run --project examples/ViewComposition -c Release -f net10.0
```

</details>

## 動作の根拠を調べる

[検証手順と Native AOT](verification.ja.md) ・ [配布物](distribution.ja.md) ・ [組み合わせ](combination-tests.ja.md) ・ [表示順](quality.ja.md) ・ [検証の限界](assurance.ja.md) ・ [性能測定](../benchmarks/README.ja.md)
