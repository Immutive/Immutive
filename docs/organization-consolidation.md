# 組織開発基盤の集約

2026-12-24 承認済み。進捗の正本は [#3](https://github.com/Immutive/Immutive/issues/3) と [#13](https://github.com/Immutive/Immutive/issues/13)。本書は切替手順と検証根拠を記録するもので、別の進捗台帳ではない。

## P0 基準

- 組織 [598f892](https://github.com/Immutive/.github/commit/598f8925520b1ab4b8652cfa4cc03a8edffb79e9)、モノレポ [f7b1c69](https://github.com/Immutive/Immutive/commit/f7b1c69bdcf69a3fc7587d9b9c37f5ad523cdc5d93d242db8c13064edf8f93bc)。
- 共通方針第8版、手順2組のコピーと品質4ファイル×2組は組織側と内容一致。組織側57ファイル（tools 32）、4製品9 ID。この時点で旧同期・監査は有効。
- モノレポ最新pushは [製品](https://github.com/Immutive/Immutive/actions/runs/51427569326)、[品質](https://github.com/Immutive/Immutive/actions/runs/51427569318)、[履歴](https://github.com/Immutive/Immutive/actions/runs/51427569345)、[候補とサイト](https://github.com/Immutive/Immutive/actions/runs/51427569396) の24ジョブ成功、延べ1,962秒。組織[監査](https://github.com/Immutive/.github/actions/runs/51408496941)29ジョブ秒。同種変更の短縮率ではない。
- 旧実装を固定SHAから取得し隔離したPython 3.12.16でオフライン実行：品質14/14、RC関連24/24。RCテストは模擬一覧と模擬クライアントのみ。ネットワーク登録・削除なし。

## 移管境界

| 組織側・現役の依存 | 切替後の役割と確認 |
|---|---|
| policy/development.md、docs/development.md、共通SKILL | ルートのpolicy、AGENTS、.agents/skills。第8版の規範を全製品へ同一PRで適用。6リンク、手順2組を現在の正本参照にする。 |
| quality/、docs/quality.md、製品のorigin.json | assurance/（既存候補一覧とv1実行証拠を区別）。実nupkg、JSON/Markdown、欠測・改変・履歴の負例維持。#8 E0〜E7 継承。 |
| tools/cycle*、docs/cycle*、docs/review/*、tools/evidence.py、tools/review.py | eng/ と docs/ に必要な計測・レビュー機能だけ移管。履歴と評価条件を保持。 |
| tools/rc_retention.py、rc_delivery.py、rc_registry.py、rc-retention.yml、docs/releases.md、release-evaluation.md | 製品台帳でRC保持候補を計算、登録・削除権限は変更しない。旧許可先はアーカイブ済み。新配布は別承認。 |
| tools/monorepo.py、monorepo_audit.py、policy_target.py、propose.py、submit.py、audit.py、process.py、quality.py、関連テスト | 同期に固有の機能を廃止。履歴・影響・証拠の検査から移管対象を分離し、eng/provenance.py、governance.ymlと統合。 |
| policy.yml、monorepo-policy.yml、外部タスク | 同期停止後は週次計測と製品影響評価をモノレポ内に残す。監査先のIssueを切替。 |
| profile/README.md | .github側に維持。案内のみ。 |

## 変更・レビュー・監査

- [共通方針](../policy/development.md)と[共通手順](../.agents/skills/immutive-development/SKILL.md)を同一コミットから参照する。共通変更は同一 PR 内で[設計・実装・試験・根拠・残件と5製品への影響](../policy/README.md)を確認する。CI の `eng/impact.py` は評価欄と対象を確認する。書き込み権限や自動マージは不要。
- `eng/provenance.py` は過去の移行コミットと品質原典を引き続き照合し、現在の案内、重複コピー、品質の入口も検査する。旧製品からの履歴、タグ、検証記録は更新しない。製品ごとの品質 CLI とテストは [v1](../assurance/v1/README.md) を参照する。9 ID の候補一覧と実パッケージの証拠は区別する。
- [開発手順](development.md)、[品質](quality.md)、[仕様レビューの比較](review/README.md)、[計測](cycle.md)、[RC と配布判断](release-route.md)を参照。旧RCの登録・保持は通信・外部コマンドを無効化した模擬試験で再現する。旧許可先を拡大しない。通常の Pages 更新とは別にパッケージの配布、削除、権限変更には個別の判断を要する。
- [旧監査 #1](https://github.com/Immutive/.github/issues/1) の監査記録は [#3](https://github.com/Immutive/Immutive/issues/3)、[旧開発基盤 #5](https://github.com/Immutive/.github/issues/5) の未解決・保留条件は [#13](https://github.com/Immutive/Immutive/issues/13)、[旧品質計画 #8](https://github.com/Immutive/.github/issues/8) の本文と E0〜E7 は [#39](https://github.com/Immutive/Immutive/issues/39) に引き継ぐ。旧 Issue は引継ぎ後も原本を保持する。旧 [#12](https://github.com/Immutive/.github/issues/12)、[#14](https://github.com/Immutive/.github/issues/14)、[#17](https://github.com/Immutive/.github/issues/17) の採否と検証値も参照できる。

## 切替と復帰

1. [準備 #38](https://github.com/Immutive/Immutive/pull/38) の統合後、切替 PR で4製品、実パッケージ、製品ごとの受入条件、履歴、品質とサイトを確認する。新旧の出力と改変の拒否を照合する。
2. 両 main と同期対象、未処理 PR、実行中のタスクを再確認する。同時更新があれば再照合する。切替 PR の合格後、外部の反映タスクを停止し、停止を確認してから切り替える。
3. モノレポの統合コミットで push CI と Pages を確認してから組織側の同期と旧ワークフローを除去する。プロフィールと案内以外の旧資料は[固定版](https://github.com/Immutive/.github/tree/598f8925520b1ab4b8652cfa4cc03a8edffb79e9)から参照する。削除対象にタグ、配布物、履歴は含めない。
4. 失敗時は外部タスクを停止したまま、必要な場合に組織側の除去 PR、続いて切替 PR の順に revert する。準備段階の品質・履歴検査を再実行し、旧設定、既存の提出済み PR、旧固定版、旧 CI の一致を確認してから旧反映を再開する。通常の製品開発を旧リポジトリへ戻さない。

## 継続評価

[週次検査](../.github/workflows/governance.yml)のサマリーと [#13](https://github.com/Immutive/Immutive/issues/13) を参照する。旧40件（各製品20件、280ジョブ）の中央値504.5秒／330秒、P90 1,049秒／774秒は歴史的な基準。切替後の効果は同種10件以上を集め、検査範囲、初回合格、見逃し、経過・延べ時間、再試行、手戻り、AI の作業と人の介入を根拠がある範囲で比較する。欠測をゼロとして扱わない。
