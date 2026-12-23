# 組織開発基盤の集約

2026-12-24 承認済み。進捗の正本は [#3](https://github.com/Immutive/Immutive/issues/3) と [#13](https://github.com/Immutive/Immutive/issues/13)。本書は切替手順と検証根拠を記録するもので、別の進捗台帳ではない。

## P0 基準

- 組織 [598f892](https://github.com/Immutive/.github/commit/598f8925520b1ab4b8652cfa4cc03a8edffb79e9)、モノレポ [f7b1c69](https://github.com/Immutive/Immutive/commit/f7b1c69bdcf69a3fc7587d9b9c37f5ad523cdc5d93d242db8c13064edf8f93bc)。
- 共通方針第8版、手順2組のコピーと品質4ファイル×2組は組織側と内容一致。組織側57ファイル（tools 32）、4製品9 ID。現行の同期・監査は有効。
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

既存の組織 Issue [#1](https://github.com/Immutive/.github/issues/1)、[#5](https://github.com/Immutive/.github/issues/5)、[#8](https://github.com/Immutive/.github/issues/8) の本文とコメントを保持し、#3/#13と品質計画の移管先 [#39](https://github.com/Immutive/Immutive/issues/39) と照合する。#8の本文全文を読み戻し照合し、旧Issueを重複として終了した。#5は#13に保留条件と過去の証拠を引継ぐ。#1は同期待ちの間は現役。終了済み [#12](https://github.com/Immutive/.github/issues/12)、[#14](https://github.com/Immutive/.github/issues/14)、[#17](https://github.com/Immutive/.github/issues/17) の採否・検証値も原本に戻れるようにする。

## 第1段階（並行検証）

- `assurance/v1/` に旧共通品質 v1 を正本の内容のまま置く。現行2製品の呼出しと公開判定はまだ置換しない。
- `eng/rc_retention.py` は既存の純粋な候補選択を再利用し、`eng/products.json` による4製品9 IDに対応する。レジストリクライアントや登録・削除ジョブは起動しない。
- `eng/rehearse_retention.py` は他リポジトリのコードをimportせず、ローカルコードで16条件を再現する。旧引数は固定した歴史入力のハッシュ検査として利用可能。
- 既存のgovernanceのeng単体テストから両候補を検証。古い品質報告エンジンの挙動を保持してから、製品の呼出し切替と統合報告の連携へ進む。

## 第2段階の切替候補

- `policy/development.md` は第8版から同期・配置だけを変更する候補。`policy/skill-candidate.md` は配置前の候補。旧採用リンクは変更せず、切替時に全製品の判断とテストを確認する。
- `eng/cycle*.py` は既存集計・自己申告区間・歴史再集計をモノレポへ移管。旧40件（SV/VC各20、280ジョブ）の計測原本を保存。オフライン10テスト成功、中央値504.5秒/330秒とP90 1,049秒/774秒を再現。CLIはモノレポのGETのみ、旧ワークフローの週次契機はまだ維持。実環境での新しい定常集計は未確認。
- P1〜P3は候補段階。既存の製品コード・パッケージ配布・権限・既存同期に手を加えていない。

## 切替と復帰の順序

1. 次のPRで方針、スキル、製品別品質呼出し、関連文書・テンプレートを同一treeの正本に向ける差分を準備。全製品の現行CI、既存と新規の悪意ある入力の拒否、過去版の根拠、計測を確認する。新しい正本は切替まで採用しない。
2. 両main・未処理PR・外部タスクの現行設定を取り直し、同時更新があれば停止して再照合。新方式の合格と旧方式の復帰可能性を確認してから外部タスクを一時停止する。同期元と同期先を同時に稼働させない。
3. モノレポの正本とgovernanceへ切替。週次監査は製品影響・未完了・品質証拠に焦点を移し、同一treeの方針を使う。切替後main CIの確認までは旧ソース・Issueを消さない。同期再開時は新方式が有効な状態で旧同期を起動しない。
4. 組織側はプロフィール・案内を残し、現役の同期を停止・整理する。旧履歴、固定SHA、タグ、配布済み資産、検証根拠を保存。新しい公開タグ、パッケージ送信・削除、権限変更は行わない。
5. 失敗時：同期タスク停止状態のまま切替PRをrevertし、両mainの旧方式照合と旧CIを確認してから旧タスクを再開。未確認を成功にしない。

P7 は同種10件以上の初回合格、見逃し、CI壁時計・延べ秒・再試行、人の介入と手戻りで評価。新規の計測基盤は作らず現行の集計を再利用する。
