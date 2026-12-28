# 移管時の Issue・PR と検証記録

この表は旧番号を調べるための移管記録。[現在の作業](https://immutive.github.io/Immutive/status/ja/#purposes) ・ [移行の確認 #7](https://github.com/Immutive/Immutive/issues/7) ・ [移行記録と配布物の照合](retirement.md)

旧番号は仕様、会話、実測の記録。旧リポジトリでの終了は開発先の変更を表す。要件の合否や試作の採用は移管先の判定を参照する。今後の PR は現在の Issue と受入 ID を記載し、過去の判断に関わるときは旧 URL も付ける。

| 現在の Issue | 対象 | 旧記録 | 未チェック項目 | コメント | 移行時の区分 |
|---|---|---|---:|---:|---|
| [#6](https://github.com/Immutive/Immutive/issues/6) | 製品構想・候補の採否 | [.github#7](https://github.com/Immutive/.github/issues/7) | 3 | 0 | 未設定 |
| [#8](https://github.com/Immutive/Immutive/issues/8) | StructuralView v1 保証範囲 | [StructuralView#16](https://github.com/Immutive/StructuralView/issues/16) | 2 | 7 | v1.0 |
| [#9](https://github.com/Immutive/Immutive/issues/9) | Editing E01〜E37 | [StructuralView#171](https://github.com/Immutive/StructuralView/issues/171) | 3 | 2 | 編集機能の統合受入 |
| [#10](https://github.com/Immutive/Immutive/issues/10) | テーマと視認性 | [StructuralView#248](https://github.com/Immutive/StructuralView/issues/248) | 2 | 0 | 編集機能の統合受入 |
| [#11](https://github.com/Immutive/Immutive/issues/11) | グリッド操作と階層見出し | [StructuralView#249](https://github.com/Immutive/StructuralView/issues/249) | 8 | 0 | 編集機能の統合受入 |
| [#12](https://github.com/Immutive/Immutive/issues/12) | FsCheck / CsCheck（保留） | [StructuralView#166](https://github.com/Immutive/StructuralView/issues/166) | 4 | 0 | 開発基盤と保守 |
| [#13](https://github.com/Immutive/Immutive/issues/13) | 影響分析と共通方針 | [StructuralView#206](https://github.com/Immutive/StructuralView/issues/206) | 1 | 9 | 開発基盤と保守 |
| [#14](https://github.com/Immutive/Immutive/issues/14) | Localization（内部共有） | [StructuralView#269](https://github.com/Immutive/StructuralView/issues/269) ・ [StructuralView#270](https://github.com/Immutive/StructuralView/pull/270) | 4 | 0 | 開発基盤と保守 |
| [#15](https://github.com/Immutive/Immutive/issues/15) | Invariants 部分更新 | [StructuralView#271](https://github.com/Immutive/StructuralView/issues/271) ・ [StructuralView#273](https://github.com/Immutive/StructuralView/pull/273) | 1 | 0 | 開発基盤と保守 |
| [#16](https://github.com/Immutive/Immutive/issues/16) | Immutability 診断の製品化 | [StructuralView#272](https://github.com/Immutive/StructuralView/issues/272) ・ [StructuralView#274](https://github.com/Immutive/StructuralView/pull/274) | 1 | 0 | 開発基盤と保守 |
| [#17](https://github.com/Immutive/Immutive/issues/17) | ValueCollections 1.x 保守 | [ValueCollections#7](https://github.com/Immutive/ValueCollections/issues/7) | 0 | 25 | 未設定 |
| [#18](https://github.com/Immutive/Immutive/issues/18) | 公開契約と Analyzer | [ValueCollections#13](https://github.com/Immutive/ValueCollections/issues/13) | 0 | 7 | 未設定 |
| [#19](https://github.com/Immutive/Immutive/issues/19) | 支援受付（保留） | [ValueCollections#18](https://github.com/Immutive/ValueCollections/issues/18) | 6 | 0 | 未設定 |

旧2製品は12件の Issue・3件の試作 PR・未チェック32項目・コメント50件。項目数は移行時の本文の集計であり、未完了要件の総数ではない。ValueCollections の保守・品質などチェック欄のなかった仕事にも継続条件を設けた。製品構想は別に3項目を引き継いだ。旧記録の番号はそれぞれのリポジトリ内でのみ有効。

- [旧 #270](https://github.com/Immutive/StructuralView/pull/270) は旧仕様との比較用。#281 以降のキー選択とフォールバックで再評価する。
- [旧 #273](https://github.com/Immutive/StructuralView/pull/273) は部分更新の試作。製品への採用時は新パスで再検証する。
- [旧 #274](https://github.com/Immutive/StructuralView/pull/274) は[照合済み](immutability-gap.md)。試作を製品に再適用しない。

[品質保証 #39](https://github.com/Immutive/Immutive/issues/39)、[開発基盤 #13](https://github.com/Immutive/Immutive/issues/13)、[方針監査 #3](https://github.com/Immutive/Immutive/issues/3) に集約した。旧 [PR #2](https://github.com/Immutive/Immutive/pull/2) の試験結果は [構成比較](measurements.md) で確認する。

## 記録を再照合する

[対応表](../eng/handover.json) には移行時の本文・全コメントの SHA-256 と3件の試作先端を記録した。旧2製品の原文は[保存した会話](../evidence/legacy-transfers.json)から確認できる。旧 URL は移行時の出典を識別するために保持する。実行ログや一時成果物には期限があるため、記録済みの試験結果と、[移行先から再取得できる配布物](retirement.md)を区別する。

- `python3 -B eng/handover.py` で旧2製品の保存記録と対応表をオフラインで照合する。移行時の終了状態、本文、コメント、移行先、試作の先端を確認する。現在の進捗は [開発ダッシュボード](https://immutive.github.io/Immutive/status/ja/#purposes) で確認する。
- 旧 main の監視、旧リポジトリへの問い合わせ、自動転送や自動取り込みは行わない。移行時の手順は `git show ef037caa:docs/backlog.md` で参照できる。検証中の差分があれば、原文を上書きせず対象の Issue で評価する。
