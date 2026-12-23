# Immutive

.NET のイミュータブルなデータを作り、比較し、編集するためのライブラリ群です。

[製品ガイド（日本語）](https://immutive.github.io/Immutive/ja/) ・ [English](https://immutive.github.io/Immutive/)

**4製品の開発先はこのリポジトリです。** [新しい Issue](https://github.com/Immutive/Immutive/issues/new) と PR はここで管理し、検査・採番・配布は製品ごとに判断します。旧 StructuralView 0.4.0 と ValueCollections 1.0.1・1.0.2 は NuGet.org で一覧非表示・非推奨です。次の安定版は [製品別の GitHub Releases](https://github.com/Immutive/Immutive/releases) で案内します。[移行の記録](https://github.com/Immutive/Immutive/issues/3) ・ [今回の設計を一例で理解する](docs/understanding.md)

| 製品 | できること | 開発と利用 |
|---|---|---|
| StructuralView | スキーマから表示・差分・編集を組み立てる。関連6パッケージ | [コード](products/StructuralView/) ・ [ガイド](https://immutive.github.io/Immutive/StructuralView/ja/) |
| Invariants | 不変条件を検査してインスタンスを作る | [コード](products/StructuralView/src/Immutive.Invariants/) ・ [ガイド](https://immutive.github.io/Immutive/Invariants/ja/) |
| ValueCollections | 値として比較できる不変コレクションを使う | [ガイド](https://immutive.github.io/Immutive/ValueCollections/ja/) ・ [API](https://immutive.github.io/Immutive/ValueCollections/ja/api/) ・ [実行例](products/ValueCollections/examples/QuickStart/) |
| Immutability | 型が持つ可変状態と検査できない外部型を区別する | [ガイド](https://immutive.github.io/Immutive/Immutability/ja/) ・ [診断一覧](products/Immutability/README.md) ・ [試作との対応](docs/immutability-gap.md) |

## 製品計画と移行

[製品ごとの計画と新しい構想](docs/roadmap.md) ・ [旧番号から現在の Issue を探す](docs/backlog.md) ・ [Pages](docs/pages-route.md) ・ [配布候補の検証](docs/release-route.md) ・ [旧リポジトリの廃止条件](docs/retirement.md)

## 開発者向け

- [共通開発方針](https://github.com/Immutive/.github/blob/main/policy/development.md) ・ [このリポジトリでの分担](AGENTS.md) ・ [製品別 CI](docs/routing.md)
- [品質をパッケージごとに確認する](assurance/README.md) ・ [統合サイトをプレビューする](portal/README.md)
- [移行元の履歴](docs/provenance.md) ・ [既存 Issue と PR](docs/backlog.md) ・ [正式移行の条件と復帰](docs/transition.md)
- [Immutability の開発を使った比較実験](https://github.com/Immutive/Immutive/blob/612edd990b9d15f75dee847af4022e571931e7780ff019f9e457b2b2e8f3187f/README.md) ・ [CI と運用の比較](docs/measurements.md)

各製品のライセンスおよび NOTICE は製品ディレクトリに保持しています。
