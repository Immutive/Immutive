# Immutive での開発

[Immutive 共通開発方針 第7版](https://github.com/Immutive/.github/blob/c79bf3e779ea18300bc02507397658e4edde62a6/policy/development.md) を適用する。4製品の開発と新規 Issue・PR の正本は Immutive/Immutive の main。[製品計画](docs/roadmap.md) と各移管先 Issue で進捗を管理し、旧番号には必ずリポジトリ名を添える。過去の検証記録を変更せず、追試や訂正は新番号に記録する。作業ごとに [未完了一覧](docs/backlog.md)、対象製品の現行 Issue、PR、実装の差分を確認する。未統合と確定済みを区別する。

## 分担

- 組織の方針と品質報告の共通実装は [Immutive/.github](https://github.com/Immutive/.github) で改訂する。リポジトリ直下は方針の適用、製品への振り分け、統合試験とサイトの組み立てを担当する。製品固有の仕様、実装と品質の判定は各製品に置く。
- StructuralView と Invariants は [製品手順](products/StructuralView/AGENTS.md)、ValueCollections は [製品手順](products/ValueCollections/AGENTS.md)、Immutability は [診断の契約](products/Immutability/README.md) に従う。各製品のコマンドは対象ディレクトリで実行する。製品配下の旧ワークフローは履歴上の入力。稼働する CI はルートの .github/workflows を確認する。
- [製品台帳](eng/products.json)にある4製品の採番は独立。0.x には旧版互換のためだけの API を追加しない。ValueCollections の 1.x は公開契約と配布済みの基準を保つ。依存する製品もテストする。検査対象をリリース対象に読み替えない。

## 進め方

1. 目的と結果を区別できる一例を確認し、最小の検査を先に用意する。既決事項は [判断記録](docs/decisions.json) とテストを確認して再利用する。
2. 同じ結論に至る選択肢は AI が処理する。利用者に見える違いがあり既存の要件から決められない場合は [判断の手順](docs/understanding.md) に従う。人向けの通常依頼を1件までに絞り、保留対象だけを止める。重大事故は同時でも即時報告する。判断に必要な例外や未確認事項は省かない。
3. 検査範囲は [変更判定](docs/routing.md) に従う。製品の変更後に `python3 eng/route.py --audit` を実行。共通変更は `python3 -B -m unittest discover -s eng` と関連する統合試験を行い、証拠と残作業を同じ Issue にまとめる。
4. 方針改訂は変更の影響を4製品ごとに確認し、同一 PR で採用版、製品ガイド、テンプレート、[適用記録](eng/provenance.json) と必要な検査を更新する。週次の差分と `eng/upstream.py` の未解決事項は #3 に集約。共通側の対象は [反映先の設定](https://github.com/Immutive/.github/blob/main/policy/target.txt) で確認する。旧2製品への新規同期は行わない。
5. 配布・権限変更・削除・本番切替は承認の範囲を個別に照合する。未回答で実行しない。技術的に検証できる作業は継続する。
