# StructuralView

**Define once. View anywhere.**

[English](README.md) ・ [チュートリアル](https://immutive.github.io/Immutive/StructuralView/ja/) ・ [ガイド](https://immutive.github.io/Immutive/StructuralView/ja/concepts/) ・ [API](https://immutive.github.io/Immutive/StructuralView/ja/api/)

モデルのどこが変わったか、一目でわかる。

一つのスキーマで不変の C# モデルを比較し、差分をツリーや表、[多言語レポート](https://immutive.github.io/Immutive/StructuralView/ja/display/#language)で確認できます。同じスキーマで、元のモデルを変えずに[下書きを編集](https://immutive.github.io/Immutive/StructuralView/ja/editing/)し、[入力を検証](https://immutive.github.io/Immutive/StructuralView/ja/editing/#validate)できます。

点の一覧を使って、スキーマの定義から[ID による選択](https://immutive.github.io/Immutive/StructuralView/ja/selection/)と[変更の比較](https://immutive.github.io/Immutive/StructuralView/ja/comparison/)まで試せます。

## 安定版を試す

[GitHub Release 1.3.0](https://github.com/Immutive/Immutive/releases/tag/structuralview/v1.3.0) から Core パッケージをダウンロードし、`./packages` に置きます。[Core で注文を比較する](docs/package-usage.ja.md)か、[モデルとアプリを別々に作る](skills/structuralview/SKILL.ja.md)手順に沿って導入できます。更新時は[互換性と移行手順](docs/compatibility.ja.md)を確認してください。

比較には Core だけで十分です。使用する StructuralView パッケージの版を揃えてください。Validation を使う場合は、Core、Validation と依存下限の [Immutive.Invariants 1.0.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.0.0) を同じフォルダーに置きます。[Invariants だけを使う](src/Immutive.Invariants/README.ja.md)こともできます。

配布時の検査は [Core 1.3.0 の品質報告](https://immutive.github.io/Immutive/ja/reports/#Immutive.StructuralView-1.3.0)で確認できます。[Invariants 品質報告](https://immutive.github.io/Immutive/Invariants/ja/#quality) では、版ごとの生成コードのサイズ、ビルド時間と検査範囲を確認できます。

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
