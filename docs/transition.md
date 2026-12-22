# 開発先の切替と復帰

[移行の記録](https://github.com/Immutive/Immutive/issues/3) ・ [製品の統合 #4](https://github.com/Immutive/Immutive/pull/4) ・ [共通方針の反映 #21](https://github.com/Immutive/.github/pull/21)

## 現在の運用

2026-12-22 JST、4製品の開発先を Immutive/Immutive に統一した。新規の Issue と PR はここで受け付け、[旧課題](backlog.md) の要件と会話は元の URL から引き継ぐ。製品ごとの検査と版管理を続ける。旧リポジトリの履歴・CI、既存の配布物、公開サイトは維持する。旧側への変更を検出した場合は、採否を確認してから対応する製品へ取り込む。

| 対象 | 記録と確認 |
|---|---|
| 開発の正本 | [統合コミット](https://github.com/Immutive/Immutive/commit/e677aadbcd3c9663a3c91db5098614fd1fd8bcdbf0cd4f291506a0f598170dd7)。マージ前の main は [16495c8](https://github.com/Immutive/Immutive/commit/16495c813d0995781a3cd71cdd979c1a0736e19f3af87a929ec8e5888167372c)。祖先とファイルは [移行履歴](provenance.md) から検証できる |
| 共通方針 | [組織側の設定](https://github.com/Immutive/.github/blob/main/policy/target.txt) を参照。monorepo では4製品の影響を評価し、未反映分だけ1件のドラフトにまとめる。[更新と復帰](https://github.com/Immutive/.github/blob/main/docs/monorepo.md) |
| 共通側の同期 | 外部タスク「Immutive 共通方針の製品反映」は組織と移行先の main へのマージを対象とする。旧2製品の同期を同時に動かさない。方針・開発手順・品質の監査は [組織の追跡欄](https://github.com/Immutive/.github/issues/1) で確認する |
| サイトと配布 | 公開元の変更、タグ作成、RC の送信・削除、NuGet.org への新規配布、旧経路の停止は個別の判断が必要 |

## 移行後の読み取り専用検査

履歴を省略せず、移行先と共通側の main を隣接するディレクトリに取得する。再現に使うのは読み取り権限だけとする。

```sh
python3 -B eng/provenance.py
python3 -B eng/upstream.py
python3 -B eng/handover.py
python3 -B eng/cutover.py
python3 -B eng/route.py --audit
python3 -B eng/route.py --replay
python3 -B eng/rehearse_retention.py ../.github
python3 -B portal/live.py
(cd ../.github && python3 -B tools/monorepo.py ../Immutive --check)
```

[凍結した比較基準](../eng/cutover.json) は移行直前のもの。`eng/cutover.py` の既定動作は旧タグと公開資産、保護ルール、旧製品の差分を再照合する。移行先の開発や組織側の更新で動く SHA は固定しない。旧 URL と配布物は [検査ワークフロー](../.github/workflows/cutover.yml) でも確認できる。`--before-cutover` は旧環境の記録の再現専用で、移行後の main には使用しない。

## 公開・配布の独立した確認事項

- [製品案内](https://immutive.github.io/Immutive/ja/) と [StructuralView](https://immutive.github.io/Immutive/StructuralView/) の[配信と復旧](pages-route.md)をモノレポに集約する。製品案内の8ファイルと `/Immutive/StructuralView/` だけを一緒に配信する。組織ルート用・候補品質用のプレビューは公開しない。
- [旧サイト](https://immutive.github.io/StructuralView/) は既存リンクのために現状を維持し、新規配信には使わない。新旧の URL で日英検索・404・Playground を確認する。移行時は `next` のみ。安定版追加時に新サイトで版間の移動を確認する。
- [タグ接頭辞](routing.md) と対象 ID ごとに、保護環境、権限を持つ配布元、資格情報の対象、既発行版との非衝突を確認する。GitHub Packages は RC のみ直近10世代。最低依存版を巻き込む場合は削除を保留し、依存側の復元を確認する。現在の共通許可先は旧リポジトリに限定。モノレポへの許可追加や NuGet.org への送信をこの移行に含めない。
- 検査済みファイルを再 pack しない。版・ハッシュ・ソース・対象環境・品質の不足項目を固定し、配布後は取得し直して署名と内容を照合する。公開済み ValueCollections 1.0.2 と同番号の今回の移行候補は配布しない。

[配布候補の検査](release-route.md) と [アーカイブの判定](retirement.md) に移行後の確認手順を記載した。

## 復帰の判定

差分不一致、監査の二重起動、検査漏れ、旧リンクの破損、誤った公開先のいずれかを検出した時点で対象の切替を中止する。正本の復帰では新規書き込みを一時停止し、切替後の差分をレビューして旧側へ移す。旧 CI を再実行し、共通側の policy/target.txt を legacy に戻し、外部タスクの監視と書き込み先を旧2製品に戻す。両経路を停止した状態で差分を確認し、旧経路だけを再開する。強制 push や旧タグの移動はしない。サイトだけの障害では [Pages の復旧手順](pages-route.md) に従い、モノレポから直前の正常な公開物を復元する。配布済みの版は上書きせず、修正版を個別に判断する。

[実施記録 #3](https://github.com/Immutive/Immutive/issues/3) には対象、承認範囲、直前と直後の SHA、成功した実行、残った例外、復帰の成否を残す。
