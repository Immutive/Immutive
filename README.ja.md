# StructuralView

**Define once. View anywhere.**

[English](README.md) ・ [公式サイト](https://immutive.github.io/StructuralView/ja/) ・ [利用ガイド](https://immutive.github.io/StructuralView/ja/docs/) ・ [Playground](https://immutive.github.io/StructuralView/ja/playground/)

StructuralView は、データの抽出・比較・表示に同じ定義を使える .NET ライブラリです。C# で型安全に項目を選び、画面・帳票・監査ログで照合ルールを共有できます。入力は不変かつ非循環のオブジェクトです。

[配布版で最初の比較](https://immutive.github.io/StructuralView/ja/docs/quick-start/) ・ [移動した明細を追う](https://immutive.github.io/StructuralView/ja/playground/?case=48&value=50) ・ [スキーマを図で試す](https://immutive.github.io/StructuralView/ja/docs/concepts/) ・ [導入を検討する](https://immutive.github.io/StructuralView/ja/docs/adoption/)

<details>
<summary>12 秒の操作例を見る</summary>

![単価を編集し、数量を選択。英語のツリーと Markdown に切り替える操作例](site/assets/media/playground.ja.gif)

</details>

## 公開版を追加する

**v0.4.0** には .NET 10 または 11 の SDK を使います。[Immutive.StructuralView.0.4.0.nupkg](https://github.com/Immutive/StructuralView/releases/download/v0.4.0/Immutive.StructuralView.0.4.0.nupkg) を展開せず、プロジェクト直下の `packages` に置き、プロジェクトのディレクトリで実行します。

```sh
dotnet package add Immutive.StructuralView --version 0.4.0 --source ./packages
```

このコマンドはローカルフォルダーだけを使います。他の配布元も使う場合は[既存の NuGet ソースを残す方法](https://immutive.github.io/StructuralView/ja/docs/overview/#公開版を追加する)を確認してください。

[v0.4.0 の実行例](https://github.com/Immutive/StructuralView/blob/v0.4.0/docs/package-usage.ja.md) ・ [配布物とリリースノート](https://github.com/Immutive/StructuralView/releases/tag/v0.4.0)

[v0.3.0 からの更新](https://immutive.github.io/StructuralView/ja/docs/compatibility/#v030-から更新する) ・ [ソースからのビルド](https://immutive.github.io/StructuralView/ja/docs/overview/#ソースからパッケージを作る) ・ [オフライン用ガイド](docs/README.ja.md) ・ [サイトを手元で動かす](site/README.ja.md) ・ [進捗](https://github.com/Immutive/StructuralView/issues/16)

[MIT License](LICENSE) ・ Copyright (c) 2026 Immutive
