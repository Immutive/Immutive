# 未完了項目を引き継ぐ

2026-12-22 JST 時点の [取得範囲](../eng/upstream.json)。既存製品には未完了の Issue 12件とドラフト PR 3件がある。組織側には Issue 4件と[反映先変更のドラフト #21](https://github.com/Immutive/.github/pull/21) がある。変更・移管や自動終了はしていない。旧 URL と会話を保持し、正式移行時に対応先を旧 Issue からもたどれるようにする。新しい開発は同じ受入条件を二重に管理しない。

| 旧番号 | 種別 | 件名 | 移行時の扱い |
|---|---|---|---|
| [StructuralView#274](https://github.com/Immutive/StructuralView/pull/274) | Draft PR | [Immutability] 深い不変性の静的診断を試作する | Immutability と仕様を照合し重複を整理 |
| [StructuralView#273](https://github.com/Immutive/StructuralView/pull/273) | Draft PR | [Invariants] 検証付き部分更新 With / TryWith を試作する | 旧ブランチを保全し、採用時は新パスで再検証 |
| [StructuralView#272](https://github.com/Immutive/StructuralView/issues/272) | Issue | [Immutability] 深い不変性の静的診断を試作する | Immutability と仕様を照合し重複を整理 |
| [StructuralView#271](https://github.com/Immutive/StructuralView/issues/271) | Issue | [Invariants] 検証付き部分更新 With / TryWith を試作する | 旧 Issue を正本として継続 |
| [StructuralView#270](https://github.com/Immutive/StructuralView/pull/270) | Draft PR | [Localization] 独立ランタイム抽出 PoC と同条件計測 (#269) | 旧ブランチを保全し、採用時は新パスで再検証 |
| [StructuralView#269](https://github.com/Immutive/StructuralView/issues/269) | Issue | [Localization] 共通多言語ランタイムの独立抽出・設計・性能検証 | 旧 Issue を正本として継続 |
| [StructuralView#249](https://github.com/Immutive/StructuralView/issues/249) | Issue | [v1.0 / UI] 構造化グリッドのヘッダー操作・階層レイアウト・汎用操作性を保証する | 旧 Issue を正本として継続 |
| [StructuralView#248](https://github.com/Immutive/StructuralView/issues/248) | Issue | [v1.0 / UI] Blazor・WPF・WinForms の外観カスタマイズとホストテーマ統合を保証する | 旧 Issue を正本として継続 |
| [StructuralView#206](https://github.com/Immutive/StructuralView/issues/206) | Issue | [開発管理] Roslyn 影響分析と受入検証の効果を評価する（独立製品化は保留） | 旧 Issue を正本として継続 |
| [StructuralView#171](https://github.com/Immutive/StructuralView/issues/171) | Issue | [Editing] 不変モデルの編集要件 E01〜E37 と後続機能の採否を管理する | 旧 Issue を正本として継続 |
| [StructuralView#166](https://github.com/Immutive/StructuralView/issues/166) | Issue | [保留] FsCheck と CsCheck の検出・縮小・再現性を比較する | 旧 Issue を正本として継続 |
| [StructuralView#16](https://github.com/Immutive/StructuralView/issues/16) | Issue | [製品計画] StructuralView のロードマップと v1 の保証範囲・採用判断 | 旧 Issue を正本として継続 |
| [ValueCollections#18](https://github.com/Immutive/ValueCollections/issues/18) | Issue | 【v1・収益化】公開時に収益化・GitHub Sponsorsを検討する | 旧 Issue を正本として継続 |
| [ValueCollections#13](https://github.com/Immutive/ValueCollections/issues/13) | Issue | 【品質】残る公開契約とAnalyzer分岐の検証を補う | 旧 Issue を正本として継続 |
| [ValueCollections#7](https://github.com/Immutive/ValueCollections/issues/7) | Issue | 【全体進捗・引き継ぎ】Immutive.ValueCollections — v1公開後の保守 | 旧 Issue を正本として継続 |
| [.github#8](https://github.com/Immutive/.github/issues/8) | Issue | [品質保証] 全NuGetパッケージの版別品質評価報告・公開導線を整備する | 共通基盤で継続 |
| [.github#7](https://github.com/Immutive/.github/issues/7) | Issue | [製品戦略] Immutive の製品ポートフォリオと新規ライブラリ構想 | 共通基盤で継続 |
| [.github#5](https://github.com/Immutive/.github/issues/5) | Issue | AI 自律開発の共通基盤を整備し、製品で引継ぎと検証の効果を確かめる | 共通基盤で継続 |
| [.github#1](https://github.com/Immutive/.github/issues/1) | Issue | 共通開発方針の反映と開発プロセスの監査 | 共通基盤で継続 |

## 対応先と保留理由

[マイルストーンと PR 先端の記録](../eng/cutover.json)で差分を検出する。StructuralView の #16 は v1.0、#171・#248・#249 は編集機能の統合受入、残り5件は開発基盤と保守を引き継ぐ。#269 と #271 はそれぞれ #270 と #273 の試作が未統合。#272 と #274 の重複判定は [Immutability の差分](immutability-gap.md) を利用する。ValueCollections の3件はマイルストーン未指定のまま保持する。組織の #21 は方針の切替手段を準備する PR で、製品の未完了件数に含めない。

## 再照合

`python3 eng/upstream.py` で3リポジトリの main と未完了一覧を再取得する。新規、終了、SHA の変化、通信失敗は要調査。変更があれば更新範囲、移管対象と検査を判断し、採用する差分だけをレビューする。自動転送・自動取り込みは行わない。マージ時は各旧リポジトリの生成物、要求、PR説明、コメント、保留理由を確認し、コミットと対にした結果を旧番号に紐づける。
