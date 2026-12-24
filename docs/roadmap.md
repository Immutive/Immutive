# Immutive の製品計画

**Immutability は Beta 候補の検証結果を基に、RC で保証する診断と利用環境を決める。** 並行して StructuralView の実機確認と ValueCollections の安定版保守を続ける。新製品の検討で既存製品の出荷を止めない。

[計画の進捗 #6](https://github.com/Immutive/Immutive/issues/6) ・ [旧リポジトリ凍結 #7](https://github.com/Immutive/Immutive/issues/7)

2026-12-23 JST からこのページを開発計画の正本とする。[旧製品構想 .github#7](https://github.com/Immutive/.github/issues/7) の比較調査・API 案・評価 ID は判断の根拠として保存する。MONO-01〜03 の[構成比較](measurements.md)を経て、[モノレポへの移行](transition.md)を決定した。個別の進捗・検証結果は[引継ぎ一覧](backlog.md)からたどる。

## 4製品の現在地

[製品台帳](../eng/products.json)の9パッケージ ID には未公開の候補も含む。StructuralView.Validation が Invariants を参照するため、Invariants の変更時には両製品を検査する。[検査範囲](routing.md)と[公開対象](release-route.md)は別に決める。現在の main 先端を対象に Product tag release の手動実行または製品タグの push で公開を承認すると、その製品・版だけを CI の検査と添付照合の成功後に GitHub Release で公開する。

| 製品と目的 | 確認済みの範囲 | 次の判断に必要なこと |
|---|---|---|
| [StructuralView](https://github.com/Immutive/Immutive/issues/8) ・同じスキーマで取得、比較、編集、検証、表示 | Core v0.4.0 は一覧非表示・非推奨。開発版は Core、Validation、Editing、Blazor、WPF、WinForms の6件 | 下記の実機結果から v1 の保証範囲を選び、候補版で再検証する |
| [Invariants](../products/StructuralView/src/Immutive.Invariants/) ・不変条件を満たすモデルの生成 | 独立パッケージ。生成した `Create` / `TryCreate` と診断を利用可能 | 単独導入と Validation 連携の両方を確認。部分更新の採否は別に決める |
| [ValueCollections](https://github.com/Immutive/Immutive/issues/17) ・値等価性を持つ不変コレクション | v1.0.1 と v1.0.2 は一覧非表示・非推奨。1.x の契約を維持 | [公開契約と Analyzer](https://github.com/Immutive/Immutive/issues/18)の変更時に等価性、所有権移管、診断を再検査し、1.0.0 実パッケージと API を照合する |
| [Immutability](../products/Immutability/README.ja.md) ・到達可能な可変状態の静的診断 | [`1.0.0-alpha.1`](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0-alpha.1) を公開。`1.0.0-rc.1` は[開発候補](immutability-release.md) | [v1 の契約と評価](../products/Immutability/quality/README.ja.md)を実パッケージで検査する。公開は版ごとに判断する |

### StructuralView の受入順

1. Windows 144 DPI の同じ画面で、[Price の項目名・エラー・フォーカス](https://github.com/Immutive/Immutive/issues/10)と[見出しの方向・優先順位](https://github.com/Immutive/Immutive/issues/11)を目視する。合成タッチ、コントラスト分岐、行順の CI 結果は別に残す。
2. [編集要件 E01〜E37](https://github.com/Immutive/Immutive/issues/9) の THEME・GRID と[統合受入](https://github.com/Immutive/StructuralView/issues/191)・[逆変換と精度保持](https://github.com/Immutive/StructuralView/issues/255)を照合し、EVAL で採用・サンプル限定・後続を区分する。
3. SCOPE で6件と Invariants の対応環境・制約を定める。CANDIDATE で API、生成、比較と保存、性能、単独参照、日英ガイドを再検査する。製品別の配布は別途判断する。

## 新機能・新製品の優先順

順序は調査と採否の優先度を示す。後続の製品に先行製品の導入を強制しない。採用を見送った場合も、次の候補を独立に評価する。

旧試作の扱いは分ける。[Immutability の要求](https://github.com/Immutive/Immutive/issues/16)と[試作](https://github.com/Immutive/StructuralView/pull/274)は比較用に残し、修正は製品側に集約する。[Invariants の試作](https://github.com/Immutive/StructuralView/pull/273)は未統合で、採用時にモノレポ上で再検証する。

| 順 | 候補・段階 | 次の検証と採否の条件 |
|---|---|---|
| 1 | **Immutability** の製品化検証。IMM-01〜04、IMM-DECISION | [試作と製品版の比較](immutability-gap.md)で合成15型・実モデル由来16型の期待値を継承。[業務モデルでの競合比較](../products/Immutability/experiments/alpha/comparison.ja.md)を基に、独立パッケージとして CLI 向けの Alpha 候補を採用。[コンパイラーの境界・未保存編集・併用](../products/Immutability/experiments/hosts/README.ja.md)を検証。Visual Studio・VS Code の診断と[ビルド・再解析の負荷](../products/Immutability/experiments/performance/README.ja.md)を確認。[P5・P6 の記録](https://github.com/Immutive/Immutive/issues/16)に版別の検査結果と公開可否を残す |
| 2 | **Invariants** の検証付き部分更新。INV-UPD-01〜03、INV-UPD-DECISION | [With / TryWith の試作](https://github.com/Immutive/Immutive/issues/15)は .NET 10/11 で36境界条件に合格。10〜20 を 30〜40 に一括変更し、30〜20 は元の状態を保って拒否する。省略と明示的な `default`、命名衝突、翻訳、実パッケージを再検査。生成量と再ビルド時間の増加を踏まえ、明示指定で生成する案を比較する |
| 3 | **Optics** の独立性調査。OPT-01〜04 | 部分更新後も通常の record や外部モデルで要求が残れば、1・3・10階層で取得、更新、合成を手書き・標準 `with`・既存実装と比較する。少なくとも2用途での簡潔さ、型安全性、失敗時の不変条件、時間・割当・生成コストを確認。既存 API で十分なら新設しない |
| 4 | **Changes** の内部試作候補。CHG-01〜04 | 編集以外にも可逆な差分が必要な場合、同一プロセスで適用と逆適用を検証する。表示上同じ 5 と 5.00 の保存精度、順序、競合時の一括拒否を確認。差分密度を変え、全保存との時間・割当・保持量を比較。UI に依存しない第2の用途と保守削減が成立すれば独立化を検討する |
| 5 | **Incremental** の長期研究。INC-01〜04 | 実アプリで再計算が負担になった場合、明示した非循環の依存グラフと同期純粋関数で試す。全再計算との一致、例外・取消後のキャッシュ、再計算回数、時間、保持量を確認。単純なメモ化・既存 OSS より効果が高く、寿命と解放を管理できる場合に進める |

## 保留中の案と再開条件

| 対象 | 方針・再開する条件 |
|---|---|
| [Localization](https://github.com/Immutive/Immutive/issues/14) ・LOC-01〜04 | 内部共通化を採用。製品外で明示キーと共通訳を区別する監査が必要になれば、.NET 標準・内部共有・独立配布を比較する。[旧試作](https://github.com/Immutive/StructuralView/pull/270)はキー選択とカルチャー補完を分けた現仕様の受入証拠に使わない |
| StateMachines ・FSM-01〜03 | 手書きや既存 OSS で満たせない状態遷移が出た場合、ガード、副作用の分離、到達可能性、反例、性能・保守負担を比較する |
| ValueObjects、Serialization | Invariants の拡張を優先。制約付き識別子の需要、不正なデータや生成経路の迂回を防ぐ復元の必要性を個別に確認する |
| History / Versioning | Changes の履歴保持量、復元と分岐の契約を確かめてから検討する。永続化や3方向マージには識別・版・競合の規則が必要 |
| Fingerprinting | Incremental にプロセス間で安定した識別が必要になったら、比較器、順序、正規化、版の契約を定める |
| グリッドと製品横断サンプル | v1 のグリッドは各 UI に含める。複数の独立用途と保守削減が確認できた場合に分離を再評価する。リファレンスアプリは採用済みの製品だけで単独導入と連携を示す |
| [影響分析](https://github.com/Immutive/Immutive/issues/13)と[テスト基盤](https://github.com/Immutive/Immutive/issues/12) | 次の共通方針改訂で影響と反映を確認。追跡漏れや誤警告を実例で再評価し、独立製品化は保留。FsCheck の再現性・縮小・保守に問題が出れば CsCheck と比較する |
| [GitHub Sponsors](https://github.com/Immutive/Immutive/issues/19) | 受付ページと受取先が確認できたときに掲載を判断する |

## 進捗を更新する場所

- 着手時は[モノレポの Issue](https://github.com/Immutive/Immutive/issues)で既存の受入 ID を引き継ぎ、期待する動作、試験名、対象コミット、測定条件、結果と未確認範囲を対応付ける。採否・優先順・再開条件が変わったらこのページを更新する。
- [品質台帳](../assurance/README.ja.md)の候補と配布済みの記録を区別する。版別報告の拡充は[組織の品質計画 E0〜E7](https://github.com/Immutive/Immutive/issues/39)と照合する。運用の切替・復帰は[移行手順](transition.md)で管理する。
- 実例で結論が分かれる判断は[判断手順](understanding.md)に従い、通常は一度に1件に絞る。採用判断、公開承認、旧経路の停止を個別に記録する。
