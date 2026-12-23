# 開発先の切替と復帰

[移行の記録](https://github.com/Immutive/Immutive/issues/3) ・ [製品の統合 #4](https://github.com/Immutive/Immutive/pull/4) ・ [共通方針の反映 #21](https://github.com/Immutive/.github/pull/21)

## 現在の運用

2026-12-22 JST、4製品の開発先を Immutive/Immutive に統一した。新規の Issue と PR はここで受け付け、[旧課題](backlog.md) の要件と会話は[原文](../evidence/legacy-transfers.json)と移管先の Issue から確認する。製品ごとの検査と版管理を続ける。通常の CI は旧2リポジトリの通信や存続に依存しない。旧2製品の GitHub Release 9件と添付19件は、[配布物の照合手順](retirement.md)に従いモノレポから取得する。

| 対象 | 記録と確認 |
|---|---|
| 開発の正本 | [統合コミット](https://github.com/Immutive/Immutive/commit/e677aadbcd3c9663a3c91db5098614fd1fd8bcdbf0cd4f291506a0f598170dd7)。マージ前の main は [16495c8](https://github.com/Immutive/Immutive/commit/16495c813d0995781a3cd71cdd979c1a0736e19f3af87a929ec8e5888167372c)。祖先とファイルは [移行履歴](provenance.md) から検証できる |
| 共通方針 | [方針・開発手順](../policy/README.md)と品質報告を同じコミットから参照し、4製品への影響を同一 PR に記録する |
| 監査 | [共通方針・判断と週次計測](../.github/workflows/governance.yml) で検査する。[旧監査の原本](https://github.com/Immutive/.github/issues/1) と[切替・復帰手順](organization-consolidation.md)を保持する |
| サイトと配布 | 公開元の変更、タグ作成、RC の送信・削除、NuGet.org への新規配布、旧経路の停止は個別の判断が必要 |

## 移行後の読み取り専用検査

モノレポのルートで次を実行する。共通方針、移管時の記録、製品の依存関係と過去の変更例、RC の保持計画をオフラインで検査する。

```sh
python3 -B eng/provenance.py
python3 -B eng/handover.py
python3 -B -m unittest eng.test_provenance eng.test_handover eng.test_retained
python3 -B eng/route.py --audit
python3 -B eng/route.py --replay
python3 -B eng/rehearse_retention.py
```

[照合表](../eng/cutover.json) は移行直前の比較基準を保持している。公開ファイルの照合には [移行先の GitHub Releases](retirement.md) を使う。旧リポジトリの監視と移行時の比較コマンドは通常の検査から外した。当時の手順は `git show ef037caa:docs/transition.md` で確認できる。

## 公開・配布の独立した確認事項

- [製品案内](https://immutive.github.io/Immutive/ja/) と4製品の[配信と復旧](pages-route.ja.md)をモノレポに集約する。main の開発版と製品ごとの公開済み Release を掲載する。組織ルートや検証用の品質候補は対象外。
- 旧2リポジトリの削除やアーカイブ設定の変更は行わない。旧 URL への転送・疎通を配信条件に含めない。新 URL で日英検索、版切替、404、Playground を確認する。
- [タグ接頭辞](routing.md) と対象 ID ごとに、保護環境、権限を持つ配布元、資格情報の対象、既発行版との非衝突を確認する。GitHub Packages は RC のみ直近10世代。最低依存版を巻き込む場合は削除を保留し、依存側の復元を確認する。旧許可先はアーカイブ済みで、登録処理はオフラインの模擬検査に限定。モノレポへの許可追加や NuGet.org への送信をこの移行に含めない。
- 検査済みファイルを再 pack しない。版・ハッシュ・ソース・対象環境・品質の不足項目を固定し、配布後は取得し直して署名と内容を照合する。公開済み ValueCollections 1.0.2 と同番号の今回の移行候補は配布しない。

[配布候補の検査](release-route.md) と [移行記録の照合](retirement.md) に移行後の確認手順を記載した。

## 復帰の判定

差分不一致、監査の二重起動、検査漏れ、移行先リンクの破損、誤った公開先のいずれかを検出した時点で対象の切替を中止する。書き込みと配布を一時停止し、モノレポの最後の正常なコミットと保管済みの証拠から復元を検証する。旧リポジトリへの同期を再開しない。強制 push や旧タグの移動はしない。サイトだけの障害では [Pages の復旧手順](pages-route.ja.md) に従い、モノレポから直前の正常な公開物を復元する。配布済みの版は上書きせず、修正版を個別に判断する。

[実施記録 #3](https://github.com/Immutive/Immutive/issues/3) には対象、承認範囲、直前と直後の SHA、成功した実行、残った例外、復帰の成否を残す。
