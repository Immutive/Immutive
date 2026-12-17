# Immutive.StructuralView 0.4.0-alpha.1

**Define once. View anywhere.**

[English guides](https://github.com/Immutive/StructuralView/blob/main/docs/README.md) · [日本語ガイド](https://github.com/Immutive/StructuralView/blob/main/docs/README.ja.md)

## English

The published version is **v0.3.0**. The GitHub links below match this `0.4.0-alpha.1` build. The [online guides](https://immutive.github.io/StructuralView/docs/) follow the latest development version.

Select fields on immutable, acyclic .NET objects and compare two snapshots. Follow order line 7 by ID, even after a reorder, and render the price change from 100 to 50 as Markdown and HTML. This package includes the .NET 10 library and the C# 14 source generator.

Both DLLs contain embedded debug symbols. Enable Source Link in your debugger to view the source for this build. When upgrading from v0.2.0, rebuild the model and its consumers together because the assembly names changed.

- [Run the complete console example](https://github.com/Immutive/StructuralView/blob/main/docs/package-usage.md) · [Use separate model and application projects](https://github.com/Immutive/StructuralView/blob/main/skills/structuralview/SKILL.md)
- [Selection diagram](https://github.com/Immutive/StructuralView/blob/main/docs/order-view.svg) · [Schemas and trees](https://github.com/Immutive/StructuralView/blob/main/docs/views.md)
- [Upgrade from v0.2.0 and rebuild](https://github.com/Immutive/StructuralView/blob/main/docs/compatibility.md) · [Upgrade from v0.1.0](https://github.com/Immutive/StructuralView/blob/main/docs/upgrade-0.2.md) · [Restore saved selections](https://github.com/Immutive/StructuralView/blob/main/docs/restart.md)

## 日本語

公開版は **v0.3.0** です。以下の GitHub リンクはこのパッケージ `0.4.0-alpha.1` に対応します。[オンラインガイド](https://immutive.github.io/StructuralView/ja/docs/)では最新の開発版を解説します。

不変かつ非循環のデータから項目を選び、変更前後の値を比較します。注文の明細を並べ替えても ID で明細 7 を追跡し、単価が 100 から 50 に変わったことを Markdown と HTML で表示できます。.NET 10 用の本体と C# 14 用のソース生成器を同梱しています。

両方の DLL にデバッグ情報を埋め込んでいます。デバッガーで Source Link を有効にすると、この版のソースを参照できます。v0.2.0 からの更新ではアセンブリ名が変わるため、モデルと利用側の両方を再ビルドしてください。

- [新しいアプリで実行する](https://github.com/Immutive/StructuralView/blob/main/docs/package-usage.ja.md) ・ [モデルとアプリを分ける](https://github.com/Immutive/StructuralView/blob/main/skills/structuralview/SKILL.ja.md)
- [図で見る注文の比較](https://github.com/Immutive/StructuralView/blob/main/docs/order-view.ja.svg) ・ [スキーマとツリーの使い分け](https://github.com/Immutive/StructuralView/blob/main/docs/views.ja.md)
- [v0.2.0 からの再ビルドと変更点](https://github.com/Immutive/StructuralView/blob/main/docs/compatibility.ja.md) ・ [v0.1.0 からの移行](https://github.com/Immutive/StructuralView/blob/main/docs/upgrade-0.2.ja.md) ・ [保存した選択の復元](https://github.com/Immutive/StructuralView/blob/main/docs/restart.ja.md)

## Example · 実行例

[Source · コード](https://github.com/Immutive/StructuralView/blob/main/examples/OrderReview/Program.cs) · [English HTML · 英語](https://github.com/Immutive/StructuralView/blob/main/examples/OrderReview/order.html) · [Japanese Markdown · 日本語](https://github.com/Immutive/StructuralView/blob/main/examples/OrderReview/order.md)

## License · ライセンス

[MIT License](https://github.com/Immutive/StructuralView/blob/main/LICENSE) · Copyright (c) 2026 Immutive

The package includes the full license in `LICENSE`. パッケージのルートに `LICENSE` を同梱しています。
