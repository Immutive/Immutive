# Immutive モノレポ検証

2026-12-22 JST ・ [単独構成との比較](https://github.com/Immutive/Immutive/actions/runs/50927520491) ・ [NuGet 連携](https://github.com/Immutive/Immutive/actions/runs/50927520532) ・ [再集計](eng/replay.py)

**提案は、既存製品の配置を当面維持し、Immutability は独立したパッケージとして試作を続けること。** この試験では、単一リポジトリでも製品を分けて開発できた。ビルド時間に一貫した優位はなく、統合の主な利点は共通更新を一つの PR で反映できる点にある。独立したリポジトリで製品別検査を実施する構成にも同じ検査の絞り込みが適用できる。

このブランチは比較用の固定スナップショット。製品の正式な開発先、公開元、利用案内は下表のリンク先を参照。既存の main、タグ、公開物、サイトを移さず、履歴は出典コミットで追跡する。ブランチの内容をそのままリリースしない。

## 構成と範囲

| ディレクトリ | 元のコミット | 試験範囲 |
|---|---|---|
| [StructuralView](products/StructuralView) | [84f3be38](https://github.com/Immutive/StructuralView/tree/84f3be3814fb08c4920fc485d2a69b3fb6526dbccc3b16169d0a75a86c836fbd) | Invariants と StructuralView 6 パッケージ。MIT。SDK 11.0.101 |
| [ValueCollections](products/ValueCollections) | [618f027e](https://github.com/Immutive/ValueCollections/tree/618f027ec77d5ce8a88940b36ef848ae9db4e287cd92b9a723b9ac2cf6c99187) | ランタイムと同梱 Analyzer。Apache-2.0、NOTICE を維持。SDK 10.0.405 |
| [Immutability](products/Immutability/eng/poc-imm) | [PR 274 の 2c356178](https://github.com/Immutive/StructuralView/tree/2c35617813f6a3bf68963600d67053f5b830326ad861384c001fc4e418889358/eng/poc-imm) | 独立導入を想定した Analyzer 試作。元のテスト用ソース 5 件と SDK 設定、MIT ライセンスを同梱。正式 NuGet は未作成 |

[取込時点](https://github.com/Immutive/Immutive/commit/60a434402846e2dced4edfdb6a771ee4279b313cfb6716a38c7ceb0148c541f8)で元の Git ツリーと照合。順に 1,015、221、14 ファイル。元の製品間で相対パスが一致する 20 件中 14 件は内容が異なるため、ルートに平置きせず製品単位で SDK とビルド設定を選択した。製品内の .github/workflows は保存用で、試験の実行定義は[ルート](.github/workflows)だけに置いた。共通方針の正本は [Immutive/.github](https://github.com/Immutive/.github/tree/c79bf3e779ea18300bc02507397658e4edde62a6) に残した。

試験中に ValueCollections の [#106](https://github.com/Immutive/ValueCollections/pull/106) がマージされた。差分は AGENTS.md と PR テンプレートで、測定用ツリーは固定した。

## 製品境界と移行時の制約

- 2 製品の src と Immutability の Analyzer の計 12 csproj に明記された ProjectReference 10 件のうち、上の 3 ディレクトリをまたぐ参照は 0 件。StructuralView 配下では Validation が Invariants を参照する。試作 Analyzer の直接パッケージ参照は Microsoft.CodeAnalysis.CSharp だけで、独立して配布できる候補。テスト用のモデルは明示的にコピーしたため、元製品の更新に自動追従しない。
- [製品別の公開規則](https://github.com/Immutive/.github/blob/50c4da9a5eabd7cf18cbc5d1019ba2b3e99bc6ec/docs/releases.md) は 8 ID を 6 + 1 + 1 の 3 単位で扱う。リポジトリをまとめても採番と承認は分ける。既存のタグは移動しない。将来の Immutability の配布単位とタグは未決定。
- 取り込んだ製品側の workflow 16 ファイル中 7 ファイルに、元リポジトリ名との一致を求める条件が計 10 行ある。[共通の RC 配布処理](https://github.com/Immutive/.github/blob/50c4da9a5eabd7cf18cbc5d1019ba2b3e99bc6ec/tools/rc_delivery.py#L27-L28) も元の 2 リポジトリを許可している。試験用リポジトリへの公開権限の追加は行っていない。移行時は製品別の承認、対象外の混入防止、製品ごとの RC 保持を隔離環境で先に検証する。

## ビルドと検査の実測

[比較実行](https://github.com/Immutive/Immutive/actions/runs/50927520491)の製品別ジョブで、修正後の同一 Git ツリーから単独構成を一時生成した。各製品内では同じ Ubuntu ランナーで順序を交互にし、復元とウォームアップ後に 4 対ずつ測定。各回、実装の C# にコメントを追加し、利用側を Release / net10.0 で増分ビルドし、直後に再ビルドした。表は各列の中央値（秒）。独立構成は製品だけをルートとする一時 Git 作業ツリーで、履歴取得、ネットワーク、別リポジトリの調整時間は測っていない。

| 対象 | 単独・編集後 | モノレポ・編集後 | 単独・無変更 | モノレポ・無変更 |
|---|---:|---:|---:|---:|
| Immutability の Probe | 0.747 | 0.761 | 0.670 | 0.642 |
| Invariants と Editing の統合テスト | 1.373 | 1.322 | 1.326 | 1.408 |
| ValueCollections のテスト | 1.510 | 1.600 | 0.995 | 1.053 |

- 両構成とも ValueCollections は net10.0 で 795 件成功、スキップ 0 件。Invariants の境界 100 組と編集連携、Immutability の合成 15 型と実モデル由来 16 型を .NET 10 / 11 で確認。一般的な不具合検出率や性能同等性の証明には使わない。
- [最初の比較](https://github.com/Immutive/Immutive/actions/runs/50927157331)では ValueCollections の単独ビルドが成功し、モノレポでは SDK 10 の Source Link が 64 桁のコミット ID を処理できず停止。Git ルートが移動して従来の補正が効かなかった。[最初の pack](https://github.com/Immutive/Immutive/actions/runs/50927253707)では Core の README に旧リポジトリ宛てのコミットリンクが 22 件残った。
- [試験用修正](https://github.com/Immutive/Immutive/commit/df8136b85b5656784307c1e93bcd95c9dc7db493b11bb598c84610e0ecefb1b5)は製品側 3 ファイルと検査スクリプト。パッケージ作成時に RepositoryUrl を指定し、[8 パッケージ](https://github.com/Immutive/Immutive/actions/runs/50927520532)の ID、リポジトリ、コミット、製品依存を照合。12 モジュールの Source Link マップを確認し、対象のソース文書延べ 273 件を Git の内容と照合。リモートから全ソースを取得する検査は対象外。
- キャッシュを分けたローカルフィードで Core・Invariants・ValueCollections の 3 件を同時復元し、生成、違反、比較、値等価性を検査した。Immutability は DLL を Analyzer として追加し、配列の IMM001 と未確認の IReadOnlyList の IMM002 を区別。配布、Windows UI、Native AOT、旧公開版互換性、全パッケージの版別品質報告、全既存 CI の移植は未検証。

## CI と管理作業

[共通スクリプトの変更](https://github.com/Immutive/Immutive/actions/runs/50927717154)では 3 製品のスモークテストが 77 ジョブ秒、[Immutability の検査だけを追加](https://github.com/Immutive/Immutive/actions/runs/50927816148)すると 1 製品で 23 ジョブ秒。後者は実コンパイラで追加 5 型・期待診断 3 件も照合した。異なる入力・ランナーで各 1 回。実行時間の純粋な短縮率は推定しない。比較専用ブランチでは products 配下を変更すると比較実験・パッケージ統合も起動する。試行用の poc/try-* では対象を選ぶスモーク検査だけを実行する。標準の PR 品質ゲートを置き換えるものではない。

[過去の固定標本](https://github.com/Immutive/.github/blob/c79bf3e779ea18300bc02507397658e4edde62a6/docs/cycle/history.md)の各 20 PR の変更ファイル延べ 515 件を製品別パスに割り当てた。同じ共通版・同じ変更パスの組だけをまとめた場合の試算。StructuralView / ValueCollections の順に 258/90、259/91、260/92、261/93、277/96、279/98、284/101。例は [#279](https://github.com/Immutive/StructuralView/pull/279) と [#98](https://github.com/Immutive/ValueCollections/pull/98)。製品ごとの機能実装を同じ PR にする仮定は置かない。

| 構成 | PR | 主 CI ジョブ | 延べランナー秒 |
|---|---:|---:|---:|
| 現行 2 リポジトリの記録 | 40 | 280 | 46,374 |
| 7 組をまとめて対象製品のみ検査する試算 | 33 | 280 | 46,374 |
| 毎回両製品の主 CI を実行する試算 | 33 | 462 | 76,517 |

対象別の試算では、元の実行時間と検査数が変わらないと仮定した。全件実行の試算は製品ごとの 20 件の平均を全 33 件に適用した。共通基盤の導入期間に集中した標本で、今後の削減率、待ち時間、課金額、AI の作業時間は別途観測が必要。Immutability の製品開発履歴は含まない。

## 再現と次の判断

- ルートで `python3 eng/replay.py` を実行すると [測定値](evidence/builds.json) と [変更ファイル](evidence/changes.json) から表を再計算できる。`python3 eng/focus.py --self-test` は対象選択を検査する。
- SDK を揃えたクリーンな試験用 clone で `python3 eng/compare.py Immutability` を実行する。StructuralView、ValueCollections も同じ形式。計測は対象ソースを一時的に編集して復元するため、未コミットの作業を含む環境で実行しない。
- `python3 eng/packages.py` で未公開のローカルフィードを検査する。版番号は試験時の開発版。公開済み同番号の成果物とは区別する。
- 正式移行を再検討する条件は、継続的な製品横断の実装変更と、リポジトリ間の調整による待ちや手戻りの実績。移行前に製品別タグ、公開権限、Source Link、Pages、履歴、Issue、共通監査、Windows・AOT を既存基準で再検証する。採用しない場合は既存の製品リポジトリで開発を続けられる。
