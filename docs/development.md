# 製品の開発を引き継ぐ

リポジトリのルートと作業中の製品で `AGENTS.md` を開く。担当が変わるときや複数の記録を照合するときは、ルートの [共通開発手順](../.agents/skills/immutive-development/SKILL.md)を使う。現在地は GitHub に一度だけ記録する。

| 判断すること | 正本と確認方法 |
|---|---|
| 何を、どの範囲で変更できるか | 人が承認した目的・制約・権限の範囲で、同じコミットの[共通方針](../policy/development.md)を適用する。製品の契約・検査はその上に具体的な条件を加える。手順は判断を補助する。矛盾した箇所の作業だけを止め、例外の対象・根拠・期限または再検討条件と承認を該当 Issue に残す。 |
| 何が残っているか | [Issues](https://github.com/Immutive/Immutive/issues)、対象 Issue の子・依存関係、関連 PR を確認する。採否の根拠は設計文書と検証記録からたどる。 |
| 何が保証されているか | 対象版の利用例・契約・実装・検査から実際の CI ジョブと配布物に戻る。開発スキルの更新だけで製品契約・必須検査・公開権限は変わらない。 |

## 作業を選ぶ

[Issue](https://github.com/Immutive/Immutive/issues) は要求・現在地・作業一覧の正本、PR は変更と検証、Actions は実行結果を担う。Projects の権限や登録状態にかかわらず Issues の検索で作業を選ぶ。

新規 Issue は重複を確認し、既存の分類ラベル・状態・親子関係を設定する。Projects への追加や同期を確認する必要はない。対象・優先度・受入条件が明確で、依存・実機・判断待ちのない作業だけを `Todo` にする。

1. 指名された作業を優先する。自律選定を委譲された場合は [AI Ready](https://github.com/Immutive/Immutive/issues?q=is%3Aissue%20is%3Aopen%20status%3ATodo%20label%3Apriority-S%2Cpriority-A%2Cpriority-B%2Cpriority-C%20-label%3Ablocked%20-label%3Adecision) で `priority-S` → `priority-A` → `priority-B` → `priority-C` の順に、該当する `area-製品名` を絞る。未分類・保留を自動選定しない。
2. 受入条件・依存先・承認範囲・担当・進行中の PR と最新 main を照合する。着手が競合しないことを確認し、Issue の Status を `In progress` にして再取得する。状態の変更は排他制御にならない。競合や取得失敗を「空き」とみなさない。
3. 待機中は `Backlog` に戻し、実機・依存待ちは [blocked](https://github.com/Immutive/Immutive/issues?q=is%3Aissue%20is%3Aopen%20label%3Ablocked)、本人の判断が必要なら [decision](https://github.com/Immutive/Immutive/issues?q=is%3Aissue%20is%3Aopen%20label%3Adecision)。理由と解除条件を Issue に記す。条件が整ったら再評価して該当ラベルを外す。保留・親の一覧は `Backlog` に置く。独立して完了できる部分だけ子に分ける。
4. レビュー時は `In review` にする。[PR](https://github.com/Immutive/Immutive/pulls) は `Refs #番号` で対象と結ぶ。`Closes` はすべての条件を満たす作業だけに使う。統合後に main の結果と残件を対象 Issue に一度記録し、完了なら閉じる。継続なら次の状態を選ぶ。終了した Issue を再開する場合も状態を見直す。

状態の正本は Issue Status とする。追加・再開時に一律で `Todo` にすると、保留中の作業も候補に入るため避ける。利用環境の検索や状態更新が未対応の場合は対象 Issue の取得で照合し、更新できない状態を未更新と明記する。必要な着手確認ができない場合は競合する実装を始めない。優先度・対象・待機理由のラベルはそのまま絞り込みに使う。既存 Projects は任意の閲覧用とし、状態同期・自動追加・ビュー設定やボードでの状態更新を開発手順に含めない。

対象版・優先度は[全体 Issue](https://github.com/Immutive/Immutive/issues/6) と担当 Issue で更新する。採否基準には[製品方針](roadmap.md)、旧番号の調査には[移管表](backlog.md)、時間の比較には[計測方法](cycle.md)を使う。

## 仕様の妥当性を確かめる

変更で利用者の結果が変わるときは、[共通手順](../.agents/skills/immutive-development/SKILL.md)に従って根拠と判別例を既存の受入条件からたどれるようにする。目的と要求、満たすべき条件、選んだ振る舞い、実現方法を区別する。次は [#281](https://github.com/Immutive/StructuralView/pull/281) による訂正を再開する場合の例。

| 確認項目 | LOC-02 の例 |
|---|---|
| 目的と根拠 | 言語を切り替え、開始前に翻訳の不足を発見する。V05 だけでは何を未訳と呼ぶか決まらない。固有キーの維持は #281 で採用した仕様。 |
| 競合する結果 | 既定に発送地の固有文、ja に共通訳だけ。言語優先では日本語を表示し不足なし。キー固定では固有文を表示し、ja の固有訳を不足として報告。 |
| 守る条件と検証 | 表示できることと訳があることを区別する。共通訳を追加しても不足は解消しない。固有訳を追加したときだけ不足が消える。生成と Reflection を同じ例で確認。 |
| 設計と履歴 | 既定ファイルでキーを決めてから言語を選ぶ。#268 の旧結果は当時の記録。表示・監査、日英の例、#269 と #16 の参照先を点検する。 |

通常は実装前に一度、要求と案を同時に突き合わせる。期待値の根拠が現行出力しかない場合や、保存・監査などに異なる影響がある場合に絞り、別の担当が案を読む前に期待を導く。たとえば値の等価性を保証しても、同値な文字列の表記の保持まで一意には決まらない。指摘が正しくても修正の方向は別途判断する。

判断待ちの Issue を `Closes` で終了しないよう統合前に確認する。判断と独立に進める PR は `Refs` を使う。判断待ちの範囲は [判断の手順](understanding.md) と対象 Issue で確認する。[比較の再実行と見直し](review/README.md)も参照する。

## 製品ごとの入口

各製品のディレクトリで `python3 eng/ci.py` を実行する。製品単位のパッケージ検証と統合検査は [変更判定](routing.md) に従う。

- StructuralView と Invariants は [製品手順](../products/StructuralView/AGENTS.md)を確認する。製品内で `python3 eng/dev.py context` を使い、要件・設計・実装・検査を逆引きする。Invariants は単独利用と Validation からの参照の両方を確認する。
- ValueCollections は [製品手順](../products/ValueCollections/AGENTS.md)を確認する。軽量検査は `python3 eng/validate.py --check`。実パッケージを使う側の検証、Analyzer の診断、1.x と公開 1.0.0 の照合は別途行う。
- Immutability は [診断の契約](../products/Immutability/README.ja.md) と [初回版の条件](immutability-release.md)を確認する。

### PR の結果が見つからないとき

モノレポのルートで Python 3.10 以降と GitHub CLI の読み取りアクセスを使う。必要な PR だけを指定する。

```sh
python3 eng/evidence.py 38
python3 eng/evidence.py --workflow integration.yml 38
```

1件1行の JSON で、既存の `Refs`・`Closes` 行の番号、PR 作成から統合までの秒数、最終 head の `pull_request` と統合 SHA の main `push` を返す。既定では PR の products.yml と main の integration.yml を照合する。結果の push_workflow に main 側の検査名を示す。必要なワークフローを `--workflow` で指定する。添付の検証や公開ワークフローは別に確認する。未統合の push は null。再試行の経過はその試行の開始から run 更新までで、課金時間・全ジョブの延べ時間とは異なる。

`linked` は本文に当該 run の直接 URL があるかを示す。古い本文に参照行や URL がなければ Issue やコメントと突き合わせる。番号の対応は run から、欠ける場合はコミットに対応する PR から確かめる。番号を特定できない候補は保留する。取得失敗・競合・未確認・成功以外は終了値が非ゼロになる。新しい head、再試行、権限、通信を確認して再実行する。成功時も個別条件の充足・レビュー・統合可否は判定しない。

## 配置と更新

同じチェックアウトのルートにある [開発スキル](../.agents/skills/immutive-development/SKILL.md) を参照する。自動検出されない場合は明示的にファイルを開く。利用者向けの製品スキルとは別に管理する。製品内のビルドや検証は開発スキルを読み込まなくても動作する。オフラインでは取得済みの版と未確認の進捗を区別する。[改訂と検証](organization-consolidation.md)では4製品への影響を同じ PR に残す。

## 改善を採用する根拠

[継続評価 #13](https://github.com/Immutive/Immutive/issues/13)（[移管前の記録](https://github.com/Immutive/.github/issues/5)） または原因に近い製品 Issue で、過去の見逃し・指摘を修正前後で再現する。期待結果と対象 SHA を先に固定し、別の事例と隣接する正常例でも比較する。検出数・誤警告・所要時間・追加の保守を分母と欠測込みで残す。承認・新規要求・変更と、既存要求の不履行による再作業を区別する。コメント数や追加コミット数から人の介入や AI の過失を推定しない。観測のためだけに入力を求めない。

効果と維持費をレビューし、根拠が弱ければ任意に留める。重複や悪化が判明したら旧手順に戻す。製品固有の対策は製品に、繰り返す判断は手順に、決定的な検査は既存ツールに戻す。方針・権限・品質ゲートの変更は人の承認範囲を確認する。独立配布の必要と維持費に見合う効果が確認できた場合にリポジトリを分ける。
