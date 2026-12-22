# 旧リポジトリをアーカイブする前に

[作業状況 #7](https://github.com/Immutive/Immutive/issues/7) ・ [製品計画](roadmap.md) ・ [引継ぎ一覧](backlog.md) ・ [移行と復帰](transition.md)

**旧リポジトリは保全条件を満たした製品から読み取り専用にする。** 開発先は Immutive/Immutive に統一した。旧リポジトリは削除しない。組織の方針、共通実装と監査を担当する Immutive/.github は対象外。

## どの記録を残すか

| 対象 | 保全する記録 | アーカイブを保留する条件 |
|---|---|---|
| [ValueCollections](https://github.com/Immutive/ValueCollections) | 移行前167コミット、5タグ・15資産、1.0.0 の互換性基準と1.0.2の公開後検査、3件の保守課題 | 新しい発行元の認証・復元・保守が未検証。1.x の既存利用者が旧リリース、ソース、シンボルを引き続き取得できることを確認する |
| [StructuralView](https://github.com/Immutive/StructuralView) | 移行前376コミット、4タグ・4資産、9件の課題と3件の試作、Invariants、日英の版履歴 | StructuralView と Invariants の配布・復元経路、移行先での再配信と復旧、アーカイブ後の旧 URL の維持が未確認 |

旧リポジトリの名前、公開範囲、履歴、タグ、配布物、試作先端やサイト保管ブランチは変更・削除しない。旧 [StructuralView #290](https://github.com/Immutive/StructuralView/pull/290) と [ValueCollections #108](https://github.com/Immutive/ValueCollections/pull/108) は開発先の案内。前者は案内のマージで公開処理を起動しないための条件も含む。[移行時の原本](../eng/upstream.json) と [案内の先端・ツリー](../eng/notices.json) は分けて検査する。旧案内を製品のソースに再取り込みしない。

## 停止前の確認順

1. [引継ぎ](backlog.md)の各行で移管先の受入条件、現在の制約、旧記録、再開条件と照合結果を確認する。旧課題は移管済みとして整理し、未採用の試作を統合しない。未処理の新しい要求、コメント、PR、ブランチ差分があればその製品の停止を保留する。
2. 下の読み取り専用検査を最新 main と旧2製品の先端で実行する。Git の完全な履歴と公衆向け GitHub API の参照権限を使う。旧サイトは [sv-pages-archive](https://github.com/Immutive/StructuralView/tree/sv-pages-archive) の現行先端と検査対象の一致を確認し、[復旧試験](../portal/README.md)を実施する。検証に必要な一時成果物の期限が切れる前に結果と再現手順を移管先へ残す。
3. [製品別の配布](release-route.md)をリハーサルする。次に実際に版を発行する時点で、承認した公開元から対象版だけを配布し、署名、公開後のパッケージ、ソースへのリンクと外部利用を検証する。確認目的だけの版は発行しない。旧送信元との重複を防ぐ。
4. [Pages](pages-route.md) の新規配信先は `/Immutive/StructuralView/`。旧 `/StructuralView/` は既存のリンク用に凍結し、新しい版を配信しない。アーカイブ前に新旧それぞれの担当者と復旧手順を確認し、配布済みパッケージからの `docs/`・`ja/docs/`、日英の検索、Playground、版選択、ダウンロードを検査する。新 URL の公開だけで旧 CI や Pages を停止しない。
5. 製品ごとに実行中のジョブ、保護設定、Actions の有効状態、外部連携と管理者を確認する。根拠、例外、対象と復帰手順を #7 に記録する。承認された対象だけ旧ワークフローを段階停止し、再照合後にアーカイブする。権限や秘密の値は記録しない。
6. 停止直後に旧 URL、全配布資産、ソース取得、旧 Issue の閲覧、新窓口を再確認する。障害時は後続の停止を中断する。承認済みの復帰範囲で該当リポジトリのアーカイブを解除し、元の有効状態と公開物を復元する。復元中も自動送信を二重に起動しない。配布済みの版は上書きしない。

```sh
python3 -B eng/provenance.py
python3 -B eng/handover.py
python3 -B eng/cutover.py
python3 -B portal/live.py
```

検査が成功してもサイト本番設定、実行中ジョブの終了、管理者権限、実配布と復帰まで自動で保証しない。アーカイブ後の追跡も #7 に記録する。
