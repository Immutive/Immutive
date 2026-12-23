# Immutive.StructuralView 0.4.0

**Define once. View anywhere.**

[English guides](https://github.com/Immutive/StructuralView/blob/main/docs/README.md) · [日本語ガイド](https://github.com/Immutive/StructuralView/blob/main/docs/README.ja.md)

## English

The GitHub links below match the source of this package. The [online guides](https://immutive.github.io/Immutive/StructuralView/docs/) follow the latest verified site.

Select fields on immutable, acyclic .NET objects and compare two snapshots. Follow order line 7 by ID after a reorder. Reuse the same comparison in Markdown, HTML, JSON and XML reports. This package includes the .NET 10 library and the C# 14 source generator.

Both DLLs embed debug symbols for Source Link. When upgrading from v0.3.0, review comparison IDs and duplicate enum keys. Update all readers before saving individual enum keys. For v0.2.0, rebuild the model and its consumers together.

- [Quick start](https://github.com/Immutive/StructuralView/blob/main/docs/quick-start.md) · [Order tutorial](https://github.com/Immutive/StructuralView/blob/main/docs/package-usage.md) · [Use separate model and application projects](https://github.com/Immutive/StructuralView/blob/main/skills/structuralview/SKILL.md)
- [Selection diagram](https://github.com/Immutive/StructuralView/blob/main/docs/order-view.svg) · [Schemas and trees](https://github.com/Immutive/StructuralView/blob/main/docs/views.md)
- [Upgrade from v0.3.0 or v0.2.0](https://github.com/Immutive/StructuralView/blob/main/docs/compatibility.md) · [Upgrade from v0.1.0](https://github.com/Immutive/StructuralView/blob/main/docs/upgrade-0.2.md) · [Restore saved selections](https://github.com/Immutive/StructuralView/blob/main/docs/restart.md)

## 日本語

以下の GitHub リンクはこのパッケージのソースに対応します。[オンラインガイド](https://immutive.github.io/Immutive/StructuralView/ja/docs/)は最新の検証済みサイトを参照します。

不変かつ非循環のデータから項目を選び、変更前後の値を比較します。並べ替えた明細 7 を ID で追い、同じ比較結果を Markdown・HTML・JSON・XML で出力できます。.NET 10 用の本体と C# 14 用のソース生成器を同梱しています。

両方の DLL に Source Link 用のデバッグ情報を埋め込んでいます。v0.3.0 から更新するときは、比較 ID と列挙キーの重複を確認します。個別の列挙キーは読み手をすべて更新してから保存します。v0.2.0 からの更新ではモデルと利用側を一緒に再ビルドしてください。

- [最初の比較](https://github.com/Immutive/StructuralView/blob/main/docs/quick-start.ja.md) ・ [注文の演習](https://github.com/Immutive/StructuralView/blob/main/docs/package-usage.ja.md) ・ [モデルとアプリを分ける](https://github.com/Immutive/StructuralView/blob/main/skills/structuralview/SKILL.ja.md)
- [図で見る注文の比較](https://github.com/Immutive/StructuralView/blob/main/docs/order-view.ja.svg) ・ [スキーマとツリーの使い分け](https://github.com/Immutive/StructuralView/blob/main/docs/views.ja.md)
- [v0.3.0・v0.2.0 からの更新](https://github.com/Immutive/StructuralView/blob/main/docs/compatibility.ja.md) ・ [v0.1.0 からの移行](https://github.com/Immutive/StructuralView/blob/main/docs/upgrade-0.2.ja.md) ・ [保存した選択の復元](https://github.com/Immutive/StructuralView/blob/main/docs/restart.ja.md)

## Example · 実行例

[Source · コード](https://github.com/Immutive/StructuralView/blob/main/examples/OrderReview/Program.cs) · [English HTML · 英語](https://github.com/Immutive/StructuralView/blob/main/examples/OrderReview/order.html) · [Japanese Markdown · 日本語](https://github.com/Immutive/StructuralView/blob/main/examples/OrderReview/order.md)

## License · ライセンス

[MIT License](https://github.com/Immutive/StructuralView/blob/main/LICENSE) · Copyright (c) 2026 Immutive

The package includes the full license in `LICENSE`. パッケージのルートに `LICENSE` を同梱しています。
