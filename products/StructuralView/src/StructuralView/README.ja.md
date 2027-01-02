# Immutive.StructuralView 1.3.0

**Define once. View anywhere.**

[English](README.md) · [日本語ガイド](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/README.ja.md)

モデルのどこが変わったか、一目でわかる。

不変かつ非循環の .NET モデルから項目を選んで比較します。たとえば、注文の明細を並べ替えても ID で明細 7 を追跡し、同じ差分を Markdown・HTML・JSON・XML で出力できます。

.NET 10 用の本体と C# 14 用のソース生成器を同梱しています。GitHub のリンクはこのパッケージのソースを、[オンラインガイド](https://immutive.github.io/Immutive/StructuralView/ja/docs/)は最新の検証済みサイトを参照します。

導入例では Core の `.nupkg` を `./packages` に置きます。

両方の DLL に Source Link 用のデバッグ情報を埋め込んでいます。v0.3.0 から更新するときは、比較 ID と列挙キーの重複を確認します。個別の列挙キーは読み手をすべて更新してから保存します。v0.2.0 からの更新ではモデルと利用側を一緒に再ビルドしてください。

- [手元で注文を比較する](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/package-usage.ja.md) ・ [モデルとアプリを分ける](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/skills/structuralview/SKILL.ja.md) ・ [初めての導入](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/quick-start.ja.md)
- [図で見る注文の比較](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/order-view.ja.svg) ・ [スキーマとツリーの使い分け](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/views.ja.md)
- [互換性と更新手順](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/compatibility.ja.md) ・ [v0.1.0 からの移行](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/upgrade-0.2.ja.md) ・ [保存した選択の復元](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/docs/restart.ja.md)

[1.3.0 の品質報告](https://immutive.github.io/Immutive/ja/reports/#Immutive.StructuralView-1.3.0)

## 実行例

[コード](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/examples/OrderReview/Program.cs) · [英語の HTML](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/examples/OrderReview/order.html) · [日本語の Markdown](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/examples/OrderReview/order.md)

## ライセンス

[MIT License](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/LICENSE) · Copyright (c) 2026 Immutive

パッケージのルートに `LICENSE` を同梱しています。
