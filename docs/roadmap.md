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
| 既存製品を優先 | 下記の段階計画P0と既存受入条件を維持。[Immutability #16](https://github.com/Immutive/Immutive/issues/16)、[ValueCollections #17](https://github.com/Immutive/Immutive/issues/17)・[#18](https://github.com/Immutive/Immutive/issues/18)、[StructuralView #8](https://github.com/Immutive/Immutive/issues/8)、[Invariants #15](https://github.com/Immutive/Immutive/issues/15) の既存性能・品質測定を活かす。新規構想で出荷をブロックしない |
| 既存製品の統合拡張（候補） | [深いネストの監査 NEST-INV-01〜04](https://github.com/Immutive/Immutive/issues/9#issuecomment-8029284050) を #9/#15/#11 で評価。Invariant付き親・集合の生成、Draftと確定済み状態の分離、複数表を跨ぐ原子的更新、階層横断制約、複数セル診断、差分検証。手書きの安全な構築経路＋現行編集を対照とし、不足だけ拡張 |
| 論理解析の独立研究（[設定契約の実験](experiments/contract-analysis/report.ja.md)） | [#54](https://github.com/Immutive/Immutive/issues/54) の INV-LOGIC-01〜03/DECISION：RoslynとSMT等による不変条件の矛盾・冗長性・等価性、意味的差分/互換性、反例、呼び出し側への意味的変更影響、生成時の違反可能性、契約合成と保存性、必要条件の逆算。合理的な範囲に限定し、先行技術・競合の再利用を優先。有限テストに頼らず保証できる範囲を広げるが、独立した仕様妥当性と実装テストは維持 |
| 発展研究（上記評価後） | #54 の制約射影による動的なUI入力範囲、修正候補・制約付き最適化、証明済み重複検証の省略。Southerの生成経路、Sum Type/網羅性・結果合成、副作用の解析、業務仕様の網羅性評価も既存手段との比較候補。#12/#13 のテスト・影響解析を重複実装しない。StateMachines の保留を解除しない |
| 既存の長期候補 | Optics / Changes / Incremental / StateMachines 等の再開条件と採否指標を下記の計画から引き継ぐ。実用途・競合差・性能利益が成立しない場合は採用しない |

代表的な横断評価モデルは [Configuration Editor](../examples/ConfigurationEditor/README.ja.md) とする。処理キュー、最小稼働数と上限、割当の総和で行間・階層間の制約を検査する。深さ 1/3/5、1万行、同一子キーを持つ別親、単一/複数項目変更、全体集計、エラー・取消・権限・移動/削除を使い、同じ意味の手書き対照と性能・利用コード量・保証範囲を比較する。追加機能は候補であって、既存製品の受入条件・配布判断の変更を意味しない。研究候補の評価順は下記の段階計画に従う。

### 製品を完成させるための実用例

[全体計画 #6](https://github.com/Immutive/Immutive/issues/6) の実証結果に合わせて順序を見直す。配分は目安とし、既存製品の出荷は研究の完了を待たない。

- **StructuralView（40%）**　[グリッドの対応範囲](../products/StructuralView/docs/design.ja.md)を基準に、通常のページ移動と、全件を評価する並べ替え・抽出を分ける。次は後者の列値取得と再描画の負担を切り分ける。権限確認は維持し、物理 144 DPI と読み上げの実機結果を下記の受入に戻す。
- **Immutability（20%）**　[再解析の比較 #78](https://github.com/Immutive/Immutive/pull/78)では小さな型グラフの割当を減らせた。編集全体の .NET 11 p95 目標は未達。[#73](https://github.com/Immutive/Immutive/issues/73) で変更文書だけの診断要求とプロジェクト全体の解析を比較し、別ファイルの親の診断更新も検査する。
- **実用例（25%）**　[設定編集](../examples/ConfigurationEditor/comparison.ja.md)では階層制約、読込競合、変換と再計算を検査。[受注・在庫 #77](https://github.com/Immutive/Immutive/pull/77)では10万商品の集計、複数注文の引当と保存失敗の復旧を検査した。次は接続ごとの全注文読込と失敗時の診断生成を測り、変更が必要な箇所を絞る。処理パイプラインは多段の再計算に実需が出たときに再検討する。
- **契約解析（15%）**　[#54](https://github.com/Immutive/Immutive/issues/54) で設定と在庫の非互換を反例で説明できた。次は数量と行数から合計の安全域を検査する。実行時の検査を維持する。[整列・非負の公開インターフェース](experiments/value-sequences/composition.ja.md)は保留。[所有権](experiments/ownership/report.ja.md)は別名の追跡が局所で閉じる場合を再評価候補とする。共有済みの履歴に対する効果が小さい [Interning](https://github.com/Immutive/Immutive/issues/68) は新たな需要を待つ。

## 4製品の現在地

[製品台帳](../eng/products.json)の9パッケージ ID には未公開の候補も含む。StructuralView.Validation が Invariants を参照するため、Invariants の変更時には両製品を検査する。[検査範囲](routing.md)と[公開対象](release-route.md)は別に決める。現在の main 先端を対象に Product tag release の手動実行または製品タグの push で公開を承認すると、その製品・版だけを CI の検査と添付照合の成功後に GitHub Release で公開する。

| 製品と目的 | 確認済みの範囲 | 次の判断に必要なこと |
|---|---|---|
| [StructuralView](https://github.com/Immutive/Immutive/issues/8) ・同じスキーマで取得、比較、編集、検証、表示 | Core v0.4.0 は一覧非表示・非推奨。開発版は Core、Validation、Editing、Blazor、WPF、WinForms の6件 | 下記の実機結果から v1 の保証範囲を選び、候補版で再検証する |
| [Invariants](../products/StructuralView/src/Immutive.Invariants/) ・不変条件を満たすモデルの生成 | 独立パッケージ。生成した `Create` / `TryCreate` と診断を利用可能 | 単独導入と Validation 連携の両方を確認。部分更新の採否は別に決める |
| [ValueCollections](https://github.com/Immutive/Immutive/issues/17) ・値等価性を持つ不変コレクション | v1.0.1 と v1.0.2 は一覧非表示・非推奨。1.x の契約を維持 | [公開契約と Analyzer](https://github.com/Immutive/Immutive/issues/18)の変更時に等価性、所有権移管、診断を再検査し、1.0.0 実パッケージと API を照合する |
| [Immutability](../products/Immutability/README.ja.md) ・到達可能な可変状態の静的診断 | [`1.0.0`](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0) を [GitHub Release 限定で公開](immutability-release.md) | [v1 の契約と評価](../products/Immutability/quality/README.ja.md)を実パッケージで検査する。公開は版ごとに判断する |

### StructuralView の受入順

1. Windows 144 DPI の同じ画面で、[Price の項目名・エラー・フォーカス](https://github.com/Immutive/Immutive/issues/10)と[見出しの方向・優先順位](https://github.com/Immutive/Immutive/issues/11)を目視する。合成タッチ、コントラスト分岐、行順の CI 結果は別に残す。
2. [編集要件 E01〜E37](https://github.com/Immutive/Immutive/issues/9) の THEME・GRID と[統合受入](https://github.com/Immutive/StructuralView/issues/191)・[逆変換と精度保持](https://github.com/Immutive/StructuralView/issues/255)を照合し、EVAL で採用・サンプル限定・後続を区分する。
3. SCOPE で6件と Invariants の対応環境・制約を定める。CANDIDATE で API、生成、比較と保存、性能、単独参照、日英ガイドを再検査する。製品別の配布は別途判断する。

## 全構想の優先度・段階的開発計画（2026-12-24 JST 改訂）

対象基準は [main 62aa504](https://github.com/Immutive/Immutive/commit/62aa50447fd55430942e9cf771580d35001fda0a4b3c9c0dd853a04918d9c0cc) と [#6](https://github.com/Immutive/Immutive/issues/6)、[#54](https://github.com/Immutive/Immutive/issues/54)、[#58](https://github.com/Immutive/Immutive/issues/58)、[#8](https://github.com/Immutive/Immutive/issues/8)〜[#18](https://github.com/Immutive/Immutive/issues/18) の関連記録。旧 [.github#7](https://github.com/Immutive/.github/issues/7) の採否基準・競合調査も継承する。**計画更新のみ。実装・配布・製品台帳追加の承認ではない。** 既存の製品別受入、対応環境、互換性、CIを維持する。

### 現状（確認した事実）
- Immutability は #16 のP0〜P6を経て **1.0.0 GitHub Releases公開済み** ([公開後検証](https://github.com/Immutive/Immutive/issues/16#issuecomment-8032584331))。初回製品化を再実施しない。診断の未確認・信頼境界を保ち1.x保守へ。
- ValueCollectionsは1.x保守中。#18 に Builder/Move・比較器・診断・互換性の継続確認がある。新研究のために公開契約を緩めない。
- StructuralView v1は #8/#9/#10/#11 の144 DPI実機確認、EVAL→SCOPE→CANDIDATEが先。正式版の依存であるInvariantsのv1条件は既存の公開手順に従う。Invariants #15 のWith/TryWithは旧試作が36条件合格、40型の再ビルド中央値800.5→1052.5 ms、未統合・AOT未測定。親/集合の生成保証は別のNEST-INV候補。
- SEM-PERF-01〜07 は [#6の原記録](https://github.com/Immutive/Immutive/issues/6#issuecomment-8030295708)、06詳細は [Semantic Quantities](https://github.com/Immutive/Immutive/issues/6#issuecomment-8031862429)、08〜14は [#58](https://github.com/Immutive/Immutive/issues/58)。新候補は資料ベースの仮説であり採用実績や性能保証ではない。

### 共通評価（計画判断の推論）

各1〜5、F=実現性（5=既存実装・標準で具体化可能、3=限定PoCが必要、1=原理的にも不明）、E=効果（5=複数実務で安全性/性能/保守に大きな利益、3=限定実務、1=利益小）、C=合成可能性（5=複数の候補の前提を提供、3=限定した連携、1=単独用途）。点数は **6F+7E+7C（100点満点）**。競合との差が小さい場合はEを抑える。Cは概念の再利用であって必須パッケージ依存を意味しない。評価は初期の限定範囲を対象とした相対推定で、事前のスコアは保証・採用判断ではない。

PoCコストは S=1–2人日、M=3–5人日、L=6–10人日、XL=10人日超の粗い企画上の規模（新規製品の完成やAI経過時間の予測ではない。既存保守・受入は別管理）。評価を打ち切れる小さな範囲で開始し、期間/工数超過時は範囲縮小・保留の理由を記録する。スコアが高くても既存出荷を優先し、依存・競合・実務需要・コストによってフェーズを決める。同フェーズでは少ない工数で不確実性を減らす候補を先に評価する。

| ID | 候補 | F/E/C | 点 | 着手 | 規模 | 根拠・競合・責務（未実証のものは評価仮説） |
|---|---|---|---:|---|---|---|
| 既存 | Immutability | 5/5/5 | 100 | 保守 | — | v1公開済み、Apex/Protomorphine比較済み。診断の保証範囲を保護。#16 |
| 既存 | ValueCollections | 5/5/5 | 100 | 保守 | — | 1.x公開契約・Move/Builder・等価性の性能回帰を監視。#17/#18 |
| 既存 | Invariants | 5/5/5 | 100 | P0 | M | INV-UPD と親・集合の構築保証を分離。既存試作あり。#15 |
| 既存 | StructuralView | 5/5/4 | 93 | P0 | M | 144 DPI実機・EVAL/SCOPE/CANDIDATE優先。#8/#9/#10/#11 |
| NEST-INV-01〜04 | 深いモデルの統合編集 | 4/5/5 | 94 | P0後半 | M–L | まず手書きモデル＋既存Editingで比較。原子性・階層制約・差分・セル診断。v1必須化しない。#9/#15/#11 |
| SEM-PERF-01 | Ownership Analysis | 3/5/5 | 88 | P1 | M | [Moveの実験](experiments/ownership/report.ja.md)で局所alias/escape/移管後利用。IDisposableAnalyzers、Futhark。外部alias未解析は不明。#6/#18 |
| INV-LOGIC | Contract Analysis | 3/5/5 | 88 | P1 | M | Souther、Z3/Zen/Dafny。[設定の整数制約で反例・差分を追試](experiments/contract-analysis/report.ja.md)。#54 |
| SEM-PERF-03 | Purity Analysis | 3/5/5 | 88 | P1後半 | M | Code Contracts/F*、局所副作用・決定性と外部呼出し。#54のIR/診断を再利用可能なら共有。#6/#54 |
| SEM-PERF-09 | Semantic Collections | 5/4/4 | 86 | P1 | S–M | [合成座標列](experiments/semantic-collections/report.ja.md)・[5 分野の境界検索と等差数列](experiments/value-sequences/report.ja.md)・[整列、非負、一意の合成](experiments/value-sequences/composition.ja.md)。生成式を使える検索で利得。ValueCollections への追加は保留。#58/#17/#18 |
| OPT | Optics | 5/4/4 | 86 | P2 | M | 旧 .github#7の競合・標準with比較。INV-UPD後にも通常record・外部型で残需要がある場合。#6 |
| CHG | Changes | 4/5/4 | 87 | P2 | M–L | JsonDiffPatch.Net/DynamicData、型付き原子的差分・逆適用。#6 |
| SEM-PERF-06 | Semantic Quantities / ValueObjects | 4/4/4 | 80 | P2 | M | Vogen/UnitsNet.Modular/Unitzが直接競合。意味型と保証・静的表現で優位がある場合のみ。単位変換→宣言済み演算→任意次元推論は別。#6 |
| SEM-PERF-05 | Immutable Tensor | 4/4/4 | 80 | P2 | M–L | System.Numerics.Tensors、既存backendを借用し寿命・alias・slice・strideを検証。#6 |
| SEM-PERF-10 | Semantic Shapes | 4/4/4 | 80 | P2 | M | xarray/DiffSharp。軸意味と座標整合の分離。Tensorの試作上で評価。#58 |
| SEM-PERF-08 | Semantic Algorithms | 3/5/4 | 81 | P3 | L | Futhark、契約・純粋性・結合律等の実行意味を確認。#58/#54 |
| SEM-PERF-04 / INC | Incremental Dataflow | 3/5/4 | 81 | P3 | L | Fusion/FSharp.Data.Adaptive/NMF Expressions。明示DAG＋手書き純粋関数で独立評価可。#6 |
| SEM-PERF-12 | Semantic Resources | 3/4/4 | 74 | P3 | L | IDisposableAnalyzers/scoped/SafeHandle。Ownershipの局所成功後にnative/asyncへ。#58 |
| SEM-PERF-11 | Semantic Precision | 3/4/3 | 67 | P3 | M–L | ReproBLAS等。精度・再現性契約を分離し、数値処理の具体的要求から。#58 |
| SEM-PERF-02 | Immutable Interning | 5/3/3 | 72 | P4条件付き | S–M | Roslyn Green Node cache。重複率・保持コストが利益を示す実モデルが出たら小試作。#6 |
| SEM-PERF-13 | Semantic Provenance | 4/4/3 | 73 | P4 | M–L | W3C PROV/DVC。Incremental、Fingerprinting、Historyの成果から由来管理。#58 |
| SEM-PERF-14 | Semantic Storage | 3/4/3 | 67 | P4 | L | Apache Arrow .NET。列走査・SoA等のボトルネックが確認できたらadapter優先。#58 |
| SEM-PERF-07 | Semantic Optimization | 2/5/4 | 75 | P4 | XL | egg/Futhark。証明・純粋性・所有権から限定アルゴリズム選択。誤最適化防止最優先。#6/#54 |
| LOC | Localization 独立化 | 4/2/3 | 59 | 保留 | M | 現行内部共通化と.NET標準優先。第三の利用需要で再評価。#14 |
| FSM | StateMachines | 4/3/3 | 66 | 保留 | M–L | Stateless/StateSmith等で不足する実用途が発生した場合。#6 |
| 既存候補 | Serialization | 4/4/4 | 80 | P2条件付き | M | System.Text.Jsonの既存機能で足りなければInvariants生成経路と復元保証を評価。#6 |
| 既存候補 | Fingerprinting | 4/4/4 | 80 | P3条件付き | M | INCでプロセス間再利用が必要な場合にのみ。通常のGetHashCodeと別契約。#6 |
| 既存候補 | History / Versioning | 4/4/3 | 73 | P4条件付き | M–L | Changesの適用・逆適用・版・保持量が成立した後。#6 |
| 既存候補 | 独立グリッド | 4/3/2 | 59 | 保留 | L | 各UI内で完結するv1を優先。独立した複数用途と保守減が条件。#11 |
| 既存候補 | 影響分析・テスト基盤の独立化 | 3/3/3 | 60 | 保留 | M–L | #12/#13の既存運用を使いFsCheck/CsCheck・Roslynと比較。管理増を避ける。 |
| 既存候補 | 製品横断リファレンスモデル | 5/4/5 | 93 | P0〜P4 | S/段階 | 設定編集の例で4製品を組み合わせ、追加範囲は実需で選ぶ。新製品・巨大アプリ・専用CIを作らない。#6 |
| #54内 | 生成経路・Sum Type/結果網羅性 | 4/4/4 | 80 | P1後半 | M | 標準C#・Southerとの比較。任意の型に対する網羅性は限定。#54 |
| #54内 | 意味差分・契約合成・必要条件逆算 | 3/5/5 | 88 | P1→P3 | M–L | INV-LOGICの段階的拡張。SymDiff/Clousot。浮動小数点・副作用を個別に扱う。#54 |
| #54内 | 制約射影・修復・証明済み省略 | 2/4/4 | 68 | P4条件付き | L–XL | 論理解析の保証・コストを確認してから。UNKNOWNは検証維持。#54 |
| 未登録案 | Semantic Relations | 4/4/4 | 80 | P2条件付き | M | 集合・親の構築とChangesに統合。参照整合性・索引・削除規則を評価。新規採用は未決。 |
| 未登録案 | Semantic Merge | 4/5/4 | 87 | P3条件付き | M–L | Changes/履歴とInvariantの原子的検証が先。別フィールドの競合を検出。 |
| 未登録案 | Semantic Uncertainty | 3/4/3 | 67 | P4条件付き | L | Quantities/Precisionと自動微分・相関の伝播。統計的仮定・誤差を明示。 |
| 未登録案 | Semantic Migration | 3/4/4 | 74 | P4条件付き | L | Serialization/Changes/#54差分。意味保存・不可逆/情報不足を判定、暗黙に修復しない。 |
| 未登録案 | Semantic Concurrency | 2/5/4 | 75 | P4条件付き | XL | Ownership/Purity/Incrementalと限定モデル。一般的スレッド安全性を断定しない。 |

未登録案5件は直近の構想を漏らさないための比較参考。新しい製品・独立Issueは作らず、競合の詳細調査と実務需要が得られた場合に既存候補への拡張として判断する。#54内の項目は同じ研究の内訳で別の製品・重複工数として扱わない。スポンサー・定常品質保証・開発管理は技術構想の採点対象外（既存の #19/#39/#13 を継続）。

### 段階計画（P0〜P4は全体の評価順であり個別Issue内のP番号を改番しない）

| 段階 | 次に着手する内容 | 終了／次への条件 |
|---|---|---|
| P0 製品優先（最優先） | StructuralView/Invariantsの現行v1受入を継続。Immutability/ValueCollectionsは保守。空き枠で #15 のINV-UPDを先に再評価し、#9/#11のNEST-INVは同じ実務例で追加候補として分ける | 既存v1受入・残件を記録し、研究がリリースをブロックしない。新しい保証は既存の受入を勝手に拡張しない |
| P1 基盤の最小実証 | (1) Semantic Collectionsは[比較済み](experiments/semantic-collections/report.ja.md)。具体的な利用先で再評価、(2) OwnershipのMove局所解析、(3) #54 の整数/論理式の矛盾・差分・反例、(4) Purityの局所分類。#54の既存IRを使える場合のみ共有。先行研究同士の完成を相互に待たない | 同一意味を満たす標準/手書き/競合と正常・誤用例を比較。誤保証の反例なし（検査範囲を明示）、UNKNOWN分離、測定された追加価値か明確な見送り理由。完全な解析器や共通基盤を先行構築しない |
| P2 構造・意味の高性能化 | Optics→Changesの既存再開順を保持（残需要が条件）。QuantitiesはVogen/Modular/Unitzとの組合せ比較、Tensor→Shapesは単一実務例の安全な軸付き演算。必要なSerialization・Relationsは既存Invariants等で十分か確認 | 既存APIで十分なら不採用。型・保証・表現・生成量・割当で実利益のある最小機能のみ製品採否を提案 |
| P3 計算・変更処理 | 明示DAGのIncremental、Algorithms、Precision、Resources。Fingerprintingは必要な場合のみ、MergeはChangesの成立後。契約合成・逆算の対象を拡張 | 全再計算/手書き/既存OSSと同一結果。キャッシュ・例外・キャンセル・精度・寿命の費用を含めて利益を確認 |
| P4 システム統合・発展 | Provenance/History、Storage、Interning、Semantic Optimization、条件付きUncertainty/Migration/Concurrency、制約射影等 | 先行PoCの証拠と実際のボトルネックを条件とし、未証明の最適化はしない。保留候補は需要が生じた場合のみ再評価 |

**実行枠:** P0の既存製品作業を先に割り当てる。研究は既存作業の独立した空き枠を使い、初回は各小試作（規模S/M）まで、同じ作業領域で競合しない場合だけ独立して進める。複数PoCの管理自体が目的にならないよう、P1の順序は最小の計測→安全性の不確実性解消を優先する。PoC着手・製品化・公開は別判断。先行候補が不採用でも、標準/手書き/競合で安全な前提を満たせれば後続評価は可能。スケジュール・対象版・新CIを追加しない。

**技術の合成関係:** Immutability＋Invariants＋ValueCollectionsの既存契約は土台。Ownership→Semantic Resources/安全な移管（immutableとは別保証）、Invariants→検証付きChanges/Quantities、Opticsは通常recordも対象で必須依存にしない。Semantic Collections→Tensor/Shapes/Storage、Contract Analysis＋Purity→Algorithms/意味差分/証明済み省略、純粋な不変入力＋等価性＋明示DAG→Incremental→必要に応じFingerprinting/Provenance。Changes→History/Merge/Migration。Quantities＋Precision→Uncertainty。各矢印は有望な再利用方向であり、保証範囲が立証されない場合は通常検証を残す。既存の唯一の製品間依存（StructuralView.Validation→Invariants）を変更しない。

**共通の検証モデル:** 独自に合成した設定、得点表、キーフレーム、商品別の注文数を使う。階層編集、等間隔と任意の座標、同名次元の不一致、設定変更に依存する再計算と結果の由来を段階的に評価する。第三者のソースやデータは利用条件を確認し、勤務先の資産・情報や本業に関連する題材を使わない。入力・誤用・独立期待値を固定して、同等の安全性と結果を持つ手書き最適版、標準、競合と時間・割当・保持量・再計算数・生成/解析/ビルド負荷・利用コード量を比較する。研究結果は #6/#54/#58 と関係する既存製品Issueの既存IDに記録し、採否後に既存品質報告へ接続する。新しい評価台帳・定期処理・CIや必須共通ランタイムは増やさない。

競合の根拠は上記Issueおよび旧 .github#7 の一次資料を継承。今回再確認した代表資料：Z3 “a theorem prover” https://github.com/Z3Prover/z3 、Fusion “caching, dependency tracking, invalidation” https://github.com/ActualLab/Fusion 、System.Text.Json “use a parameterized constructor” https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/immutability 。全競合の固定版再実行・性能・ライセンス調査および実装テストは今後の各評価で行う。点数と順序を競合に対する実測優位性と解釈しない。

## 既存製品・既存候補の詳細な受入・再開条件

上記の段階計画が全候補の評価順の正本となる。以下は従来の個別採否条件を継承し、Optics→Changes→Incremental の再開条件を保持する。番号は従来の記録順であり、新規研究の優先順位と混同しない。後続の製品に先行製品の導入を強制しない。

旧試作の扱いは分ける。[Immutability の要求](https://github.com/Immutive/Immutive/issues/16)と[試作](https://github.com/Immutive/StructuralView/pull/274)は比較用に残し、修正は製品側に集約する。[Invariants の試作](https://github.com/Immutive/StructuralView/pull/273)は未統合で、採用時にモノレポ上で再検証する。

| 順 | 候補・段階 | 次の検証と採否の条件 |
|---|---|---|
| 1（完了・保守へ） | **Immutability** の製品化検証。IMM-01〜04、IMM-DECISION | [試作と製品版の比較](immutability-gap.md)で合成15型・実モデル由来16型の期待値を継承。[業務モデルでの競合比較](../products/Immutability/experiments/alpha/comparison.ja.md)を基に、独立パッケージとして CLI 向けの Alpha 候補を採用。[コンパイラーの境界・未保存編集・併用](../products/Immutability/experiments/hosts/README.ja.md)を検証。Visual Studio・VS Code の診断と[ビルド・再解析の負荷](../products/Immutability/experiments/performance/README.ja.md)を確認。[P5・P6 の記録](https://github.com/Immutive/Immutive/issues/16)に版別の検査結果と公開可否を残す |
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
