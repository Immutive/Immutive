# StructuralView

**Define once. View anywhere.**

[English](README.md) ・ [公式サイト](https://immutive.github.io/StructuralView/ja/) ・ [利用ガイド](https://immutive.github.io/StructuralView/ja/docs/) ・ [Playground](https://immutive.github.io/StructuralView/ja/playground/)

並べ替えたら、画面と帳票で単価が違う。[それぞれ、どの明細を追っているでしょうか。](https://immutive.github.io/StructuralView/ja/playground/?case=48&value=50)

StructuralView では、照合規則を C# で一度だけ定義します。不変かつ非循環の .NET オブジェクトから項目を選んで比較し、同じ結果を画面や帳票に使えます。[スキーマを図で試す](https://immutive.github.io/StructuralView/ja/docs/concepts/) ・ [導入を検討する](https://immutive.github.io/StructuralView/ja/docs/adoption/)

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
