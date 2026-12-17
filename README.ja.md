# StructuralView

**Define once. View anywhere.**

[English](README.md) ・ [公式サイト](https://immutive.github.io/StructuralView/ja/) ・ [利用ガイド](https://immutive.github.io/StructuralView/ja/docs/) ・ [Playground](https://immutive.github.io/StructuralView/ja/playground/)

StructuralView は、不変かつ非循環の .NET オブジェクトから項目を選び、値を読み取って比較するライブラリです。注文の明細を ID で追跡し、同じ比較結果をツリー、表、レポートに使えます。

<details>
<summary>12 秒の操作例を見る</summary>

![単価を編集し、数量を選択。英語のツリーと Markdown に切り替える操作例](site/assets/media/playground.ja.gif)

</details>

## 公開版を追加する

**v0.3.0** には .NET 10 または 11 の SDK を使います。[Immutive.StructuralView.0.3.0.nupkg](https://github.com/Immutive/StructuralView/releases/download/v0.3.0/Immutive.StructuralView.0.3.0.nupkg) を展開せず、プロジェクト直下の `packages` に置き、プロジェクトのディレクトリで実行します。

```sh
dotnet package add Immutive.StructuralView --version 0.3.0 --source ./packages
```

このコマンドはローカルフォルダーだけを使います。他の配布元も使う場合は[既存の NuGet ソースを残す方法](https://immutive.github.io/StructuralView/ja/docs/overview/#公開版を追加する)を確認してください。

[v0.3.0 の実行例](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/package-usage.ja.md) ・ [配布物とリリースノート](https://github.com/Immutive/StructuralView/releases/tag/v0.3.0)

このブランチは **開発版 `0.4.0-alpha.1`** です。[ソースからのビルド](https://immutive.github.io/StructuralView/ja/docs/overview/#ソースからパッケージを作る) ・ [オフライン用ガイド](docs/README.ja.md) ・ [サイトを手元で動かす](site/README.ja.md) ・ [開発状況](https://github.com/Immutive/StructuralView/issues/16)

[MIT License](LICENSE) ・ Copyright (c) 2026 Immutive
