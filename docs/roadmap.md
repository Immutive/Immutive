# Immutive の製品計画

**Immutability は [P6 の検証結果](https://github.com/Immutive/Immutive/issues/16#issuecomment-8030464526)を基に、1.0.0 を初回安定版とする。** 並行して StructuralView の実機確認と ValueCollections の安定版保守を続ける。新製品の検討で既存製品の出荷を止めない。

[計画の進捗 #6](https://github.com/Immutive/Immutive/issues/6) ・ [旧リポジトリ凍結 #7](https://github.com/Immutive/Immutive/issues/7)

2026-12-23 JST からこのページを開発計画の正本とする。[旧製品構想 .github#7](https://github.com/Immutive/.github/issues/7) の比較調査・API 案・評価 ID は判断の根拠として保存する。MONO-01〜03 の[構成比較](measurements.md)を経て、[モノレポへの移行](transition.md)を決定した。個別の進捗・検証結果は[引継ぎ一覧](backlog.md)からたどる。

## Immutive の設計思想（2026-12-24 合意）

> **Define meaning. Derive behavior.**  
> 意味を定義し、振る舞いを導出する。

Immutive は、C# の型・属性・関数を使って値の意味を明示し、機械が解釈・検証できる形にする .NET ライブラリ群を目指す。値の同一性、構築後の不変性、正当性、構造、変化、計算依存関係、状態遷移などを、実行可能な契約として必要な範囲で記述する。一度記述した意味から、型安全な API、生成・更新、比較、検証、表示・編集、処理の合成、最適化を導出し、同じ意味の二重定義と実装の不一致を減らす。

**不変性を利用した高性能・低メモリは、簡潔な API・型安全性・正しさと並ぶ設計上の柱とする。** 不変性をコピーや抽象化の追加コストの理由にしない。安全な再利用・並行参照・差分処理・計算結果の再利用を可能にする前提として活かす。不変性だけで高速化が保証されるとは主張せず、同じ意味を満たす比較対象で定量評価する。

- 標準 C# を優先。独自 DSL や一律の基盤・実行時依存を増やさず、必要なメタデータと解析可能な部分を利用する。意味を定義する責務と実装・UI・外部副作用を分離し、製品は単独利用できる。
- Source Generator、Analyzer、型情報を優先して、実行時のリフレクション・ボックス化・間接呼び出し・重複検証・不要な確保を減らす。採用は実測に基づき、生成サイズ・ビルド性能も含めて比較する。
- 実行時の不変条件保証、論理的証明、独立した業務要求の妥当性、実装テストを区別する。解析不能・未確認を合格としない。ソルバーなど重い解析は任意の開発時ツールとし、証明なしに実行時検証を除去しない。
- StructuralView 固有の「Define once. View anywhere.」を維持する。上のフレーズは製品横断の設計思想であり、未実装機能の提供を約束するものではない。

### 意味と振る舞いの製品別対応

| 意味（定義するもの） | 製品・候補 | 導出する振る舞い |
|---|---|---|
| 値の同一性 | ValueCollections（既存） | 値等価比較・ハッシュ・安全な所有権境界 |
| 値の時間的な不変性 | Immutability（既存） | 深い不変性の静的診断 |
| 値の正当性 | Invariants（既存） | 検証済みの生成・更新、違反情報。親・集合への拡張は候補 |
| 値の論理的構造 | StructuralView（既存） | 同一スキーマで取得、比較、表示、編集、検証 |
| 値の部分・合成 | Optics（既存構想） | 型安全なネストアクセス・更新・合成 |
| 値の変化 | Changes（既存構想） | 差分、適用・逆適用、Undo/Redo、履歴の基礎 |
| 計算依存関係 | Incremental（既存構想） | 必要な再計算、キャッシュの失効と再利用 |
| 状態・遷移・生成経路 | StateMachines 等（保留） | 型による遷移、許可された生成経路、結果の網羅性（標準 C# と既存ライブラリを優先） |
| 契約の論理的関係 | Contract Analysis（仮称・研究候補） | 矛盾・冗長性、反例、意味的互換性、契約合成・保存性、必要条件の逆算 |

### 高性能・低メモリを実現する開発方針

| 技術候補 | 狙い・評価する制約 |
|---|---|
| 構造共有、Copy-on-write、Builder、一括更新 | 変更のある経路だけ再構築、無変更ノードの再利用。コレクションの変更密度に応じた配列/永続構造/Builderの比較。所有権移管・Move系は別名参照を残さない明示的な契約の範囲のみ。安全性を性能のために黙って緩めない |
| 値等価性とハッシュ・比較の高速化 | 参照同一性の短絡、比較器の特殊化、必要な計算の再利用。ハッシュだけで等価性を断定しない。比較器・順序・精度を守る |
| 差分処理と増分検証・計算 | 変更パスと依存関係で処理対象を縮小。局所規則と全体集計を区別し、未解析の依存は保守的に再評価。確定時の保証を維持 |
| 生成・解析による低オーバーヘッド | 静的に分かる情報を利用し、必要十分なコードを生成。実行時の不要な反射や動的ディスパッチを削減。生成量・JIT/AOT・ビルド負担とのトレードオフ |
| 不変スナップショットの共有・並行利用 | 保持中のスナップショットを再利用し、コピー・同期の削減余地を検証。キャッシュ・可変外部状態・公開/寿命管理には別途安全な同期が必要 |
| 契約に基づく検証・計算の省略 | 成立が証明された契約だけを対象に研究。信頼境界、証明の対象コード・前提・失効条件、C# の実行意味を維持。初期は計測・解析のみ |

性能評価は既存の[品質報告](../assurance/README.ja.md)と製品別の計測に集約し、新しい CI や管理制度は設けない。代表操作ごとに手書きの最適実装（同等の結果・契約を持つ mutable 実装も可能な範囲で対照にする）、.NET 標準、既存の高速な競合、現行版を比較する。時間（遅延・スループット）、割当・保持メモリ、再計算数、入力規模、変更密度、スレッド数、生成サイズ・JIT/AOT・ビルド時間を必要に応じて測定する。根拠のある理論下限/計算量と実測を区別し、ホットパスでは不要な割当ゼロや手書きに近いオーバーヘッドを目標にできるか評価する。単一の速さや一律の閾値を全製品に強制せず、正しい同一結果を比較前に確認する。[共通開発方針](../policy/development.md)の既存基準を適用する。

### 今回の横断構想と開発への反映

| 段階 | 評価候補と既存管理先 |
|---|---|
| 既存製品を優先 | 下記の現行の開発順を維持。[Immutability #16](https://github.com/Immutive/Immutive/issues/16)、[ValueCollections #17](https://github.com/Immutive/Immutive/issues/17)・[#18](https://github.com/Immutive/Immutive/issues/18)、[StructuralView #8](https://github.com/Immutive/Immutive/issues/8)、[Invariants #15](https://github.com/Immutive/Immutive/issues/15) の既存性能・品質測定を活かす。新規構想で出荷をブロックしない |
| 既存製品の統合拡張（候補） | [深いネストの監査 NEST-INV-01〜04](https://github.com/Immutive/Immutive/issues/9#issuecomment-8029284050) を #9/#15/#11 で評価。Invariant付き親・集合の生成、Draftと確定済み状態の分離、複数表を跨ぐ原子的更新、階層横断制約、複数セル診断、差分検証。手書きの安全な構築経路＋現行編集を対照とし、不足だけ拡張 |
| 論理解析の独立研究（未着手） | [#54](https://github.com/Immutive/Immutive/issues/54) の INV-LOGIC-01〜03/DECISION：RoslynとSMT等による不変条件の矛盾・冗長性・等価性、意味的差分/互換性、反例、呼び出し側への意味的変更影響、生成時の違反可能性、契約合成と保存性、必要条件の逆算。合理的な範囲に限定し、先行技術・競合の再利用を優先。有限テストに頼らず保証できる範囲を広げるが、独立した仕様妥当性と実装テストは維持 |
| 発展研究（上記評価後） | #54 の制約射影による動的なUI入力範囲、修正候補・制約付き最適化、証明済み重複検証の省略。Southerの生成経路、Sum Type/網羅性・結果合成、副作用の解析、業務仕様の網羅性評価も既存手段との比較候補。#12/#13 のテスト・影響解析を重複実装しない。StateMachines の保留を解除しない |
| 既存の長期候補 | Optics / Changes / Incremental / StateMachines 等の再開条件と採否指標を下記の計画から引き継ぐ。実用途・競合差・性能利益が成立しない場合は採用しない |

代表的な横断評価モデルは分析メソッド（複数チャネル、測定区間、親の測定時間、行間・階層間制約）とする。深さ 1/3/5、1万行、同一子キーを持つ別親、単一/複数項目変更、全体集計、エラー・取消・権限・移動/削除を使い、同じ意味の手書き対照と性能・利用コード量・保証範囲を比較する。追加機能は候補であって、既存の受入条件・優先度・配布判断の変更を意味しない。

## 4製品の現在地

[製品台帳](../eng/products.json)の9パッケージ ID には未公開の候補も含む。StructuralView.Validation が Invariants を参照するため、Invariants の変更時には両製品を検査する。[検査範囲](routing.md)と[公開対象](release-route.md)は別に決める。現在の main 先端を対象に Product tag release の手動実行または製品タグの push で公開を承認すると、その製品・版だけを CI の検査と添付照合の成功後に GitHub Release で公開する。

| 製品と目的 | 確認済みの範囲 | 次の判断に必要なこと |
|---|---|---|
| [StructuralView](https://github.com/Immutive/Immutive/issues/8) ・同じスキーマで取得、比較、編集、検証、表示 | Core v0.4.0 は一覧非表示・非推奨。開発版は Core、Validation、Editing、Blazor、WPF、WinForms の6件 | 下記の実機結果から v1 の保証範囲を選び、候補版で再検証する |
| [Invariants](../products/StructuralView/src/Immutive.Invariants/) ・不変条件を満たすモデルの生成 | 独立パッケージ。生成した `Create` / `TryCreate` と診断を利用可能 | 単独導入と Validation 連携の両方を確認。部分更新の採否は別に決める |
| [ValueCollections](https://github.com/Immutive/Immutive/issues/17) ・値等価性を持つ不変コレクション | v1.0.1 と v1.0.2 は一覧非表示・非推奨。1.x の契約を維持 | [公開契約と Analyzer](https://github.com/Immutive/Immutive/issues/18)の変更時に等価性、所有権移管、診断を再検査し、1.0.0 実パッケージと API を照合する |
| [Immutability](../products/Immutability/README.ja.md) ・到達可能な可変状態の静的診断 | [`1.0.0-alpha.1`](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0-alpha.1) を公開。`1.0.0` は [GitHub Release 限定](immutability-release.md) | [v1 の契約と評価](../products/Immutability/quality/README.ja.md)を実パッケージで検査する。公開は版ごとに判断する |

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
