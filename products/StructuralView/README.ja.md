# StructuralView

**Define once. View anywhere.**

[English](README.md) ・ [チュートリアル](https://immutive.github.io/Immutive/StructuralView/ja/) ・ [ガイド](https://immutive.github.io/Immutive/StructuralView/ja/concepts/) ・ [API](https://immutive.github.io/Immutive/StructuralView/ja/api/)

StructuralView は、不変の C# モデルの構造を一度定義し、値の読み取り、比較、ツリーや表の表示、[多言語レポートの作成](https://immutive.github.io/Immutive/StructuralView/ja/display/#language)に同じスキーマを使えるライブラリです。開発版では、元の値を残したまま[下書きを編集](https://immutive.github.io/Immutive/StructuralView/next/ja/editing/)し、[入力を検証](https://immutive.github.io/Immutive/StructuralView/next/ja/editing/#validate)できます。

公式サイトでは v1.0 の公開まで開発版を案内します。点の一覧を使って、スキーマの定義から[ID による選択](https://immutive.github.io/Immutive/StructuralView/ja/selection/)と[変更の比較](https://immutive.github.io/Immutive/StructuralView/ja/comparison/)まで試せます。

開発候補の [Invariants 品質報告](https://immutive.github.io/Immutive/StructuralView/next/ja/invariants/#quality) には、生成コードのサイズ、ビルド時間と検査範囲を掲載します。

## 開発版を試す

点の一覧を ID で照合し、座標の変化を調べます。[サンプル一式](https://immutive.github.io/Immutive/StructuralView/next/sample.zip)にモデルと同じ版のソースが含まれます。.NET 10 SDK、または .NET 11 SDK と .NET 10 ランタイムを用意し、展開したフォルダーで実行してください。

```sh
dotnet run --project website/quickstart
```

変わったのは X 座標だけです。点 A は 10 から 15 に、点 B は 20 から 25 に移動します。[コード全体を読む](https://immutive.github.io/Immutive/StructuralView/next/ja/guide/#run)

[サイトを手元で動かす](website/operations.ja.md) ・ [進捗](https://github.com/Immutive/Immutive/issues/8)

## 旧版の記録

[Core 0.4.0](https://www.nuget.org/packages/Immutive.StructuralView/0.4.0) は非掲載です。既存のプロジェクトを調べるときは、[当時の導入手順](https://github.com/Immutive/Immutive/blob/3711fc43d00c30c4c8c84c72120580f08016d2ec11098110296c7c6cccc3ad03/docs/overview.ja.md#公開版を追加する)、[ソースのビルド](https://github.com/Immutive/Immutive/blob/3711fc43d00c30c4c8c84c72120580f08016d2ec11098110296c7c6cccc3ad03/docs/overview.ja.md#ソースからパッケージを作る)、[v0 のガイド](docs/README.ja.md)を参照してください。

[MIT License](LICENSE) ・ Copyright (c) 2026 Immutive
