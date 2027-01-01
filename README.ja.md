# Immutive

**Define meaning. Derive behavior.**

Immutive は、利用者が目的を安全かつ高効率に達成できるソフトウェアを作るための .NET ライブラリ群です。C# で型や規則を一度定義し、そこから導いた比較・検証・編集の操作を組み合わせます。

[English](README.md) ・ [製品ガイド](https://immutive.github.io/Immutive/ja/)

[Configuration Editor を試す](examples/ConfigurationEditor/README.ja.md)と、処理の上限とキューの割当をまとめて編集し、差分を確認して以前の設定に戻せます。

[注文と在庫の管理](examples/BusinessDataManagement/README.ja.md)では、商品10万件の検索と、複数の注文にまたがる在庫引当を SQLite で試せます。引当可能な在庫が40個の商品を2行に分けて13個と28個注文すると、両方の数量欄にエラーが出ます。28個を27個に直すと、全明細をまとめて保存できます。

[装置制御・データ処理・レポーティング](examples/WorkflowLab/README.ja.md)では、応答が消えた移動指示を再送せずに確定し、不正な行を含む一括取込をやり直し、集計から答えを確定できる場合だけレポートを発行できます。

[Invariants と Purity を併用する注文例](products/Purity/Guide.ja.md#invariants-の規則を検査する)では、数量0と割引率101%の誤りを一度に返します。単価の規則で `||` を `|` に変えると、数量0でも除算するため、この例では `PURE002` がビルドエラーになります。

| 製品 | できること | 開発と利用 |
|---|---|---|
| StructuralView | モデルの変更点がひと目でわかる | [コード](products/StructuralView/) ・ [ガイド](https://immutive.github.io/Immutive/StructuralView/ja/) |
| Invariants | 条件を満たすモデルだけを作る | [コード](products/StructuralView/src/Immutive.Invariants/) ・ [ガイド](https://immutive.github.io/Immutive/Invariants/ja/) |
| ValueCollections | 不変コレクションを中身で比べる | [ガイド](https://immutive.github.io/Immutive/ValueCollections/ja/) ・ [API](https://immutive.github.io/Immutive/ValueCollections/ja/api/) ・ [実行例](products/ValueCollections/examples/QuickStart/) |
| Immutability | データ構造の不変性をビルドの合格条件にする | [ガイド](https://immutive.github.io/Immutive/Immutability/ja/) ・ [診断一覧](products/Immutability/README.ja.md) ・ [試作との対応](docs/immutability-gap.md) |
| Purity | C# の計算結果を変える隠れた入力を見つける | [使い始める](https://immutive.github.io/Immutive/Purity/ja/) ・ [API](https://immutive.github.io/Immutive/Purity/ja/api/) ・ [開発版](https://immutive.github.io/Immutive/Purity/next/ja/) ・ [最初の例](products/Purity/examples/FirstCheck/Program.cs) |
| Optimize（ローカル検証用 beta） | 不変リストの編集後に整数集計を再利用する | [ガイド](https://immutive.github.io/Immutive/Optimize/ja/) · [ソース](products/Optimize/README.ja.md) |
| SemanticCollections（ソースのみ） | 整列済みの列で、補正後も順序を守りながら両端の同じ値をすべて数える | [ガイド](https://immutive.github.io/Immutive/SemanticCollections/ja/) · [ソース](products/SemanticCollections/README.ja.md) |
| Interning（ソースのみ） | 小数の桁の違いを保ちながら、同じ構造のレコードとその子を共有する | [ガイド](https://immutive.github.io/Immutive/Interning/ja/) · [ソース](products/Interning/README.ja.md) |
| Memoization（ソースのみ） | 不変な入力の一致条件と保持期間を決めて計算結果を再利用する | [ガイド](https://immutive.github.io/Immutive/Memoization/ja/) · [ソース](products/Memoization/README.ja.md) |
| StateMachines（[1.0.0-rc.1](https://github.com/Immutive/Immutive/releases/tag/statemachines/v1.0.0-rc.1)） | イベントを処理し、コマンドを発行し、同じ遷移で反例を探す | [ガイド](https://immutive.github.io/Immutive/StateMachines/ja/) · [ソース](products/StateMachines/README.ja.md) · [使用例](https://immutive.github.io/Immutive/StateMachines/ja/workflows/) |
| RollingStatistics（プレビュー） | 直近の測定値から平均、標本分散、最小値、最大値を更新する | [ガイド](https://immutive.github.io/Immutive/RollingStatistics/ja/) · [ソース](products/RollingStatistics/README.ja.md) |

**各製品の開発先はこのリポジトリです。** Optimize、SemanticCollections、Interning、Memoization はソースから試せる開発版です。 [新しい Issue](https://github.com/Immutive/Immutive/issues/new) と PR はここで管理し、検査・採番・配布は製品ごとに判断します。旧 StructuralView 0.4.0 と ValueCollections 1.0.1・1.0.2 は NuGet.org で一覧非表示・非推奨です。次の安定版は [製品別の GitHub Releases](https://github.com/Immutive/Immutive/releases) で案内します。[移行の記録](https://github.com/Immutive/Immutive/issues/3) ・ [今回の設計を一例で理解する](docs/understanding.md)

## 復元した版のスキルを探す

対象プロジェクトの `obj/project.assets.json` で対象フレームワークの解決結果を確認します。依存先を含め、各パッケージの `libraries` にある `path` を `packageFolders` の該当ルートからたどり、`skills/<name>/SKILL.md` を開きます。スキルのない旧版では同じ場所のパッケージ直下の README を参照します。更新・削除後は再確認してください。キャッシュには別プロジェクトの版も残ります。AI への登録は任意です。

## 製品計画と移行

[開発ダッシュボード](https://immutive.github.io/Immutive/status/ja/#purposes)で、Immutive の理念から各製品の目的、具体的な作業と進捗までたどれます。

[設計思想と採否基準](docs/design-principles.md) ・ [旧番号から現在の Issue を探す](docs/backlog.md) ・ [Pages](docs/pages-route.ja.md) ・ [配布候補の検証](docs/release-route.md) ・ [旧リポジトリの凍結手順](docs/retirement.md)

## 開発者向け

- [共通開発方針](policy/development.md) ・ [このリポジトリでの分担](AGENTS.md) ・ [製品別 CI](docs/routing.md)
- [品質をパッケージごとに確認する](assurance/README.ja.md) ・ [統合サイトをプレビューする](portal/README.ja.md)
- [移行元の履歴](docs/provenance.md) ・ [正式移行の条件と復帰](docs/transition.md)
- [Immutability の開発を使った比較実験](https://github.com/Immutive/Immutive/blob/612edd990b9d15f75dee847af4022e571931e7780ff019f9e457b2b2e8f3187f/README.md) ・ [CI と運用の比較](docs/measurements.md)

各製品のライセンスおよび NOTICE は製品ディレクトリに保持しています。
