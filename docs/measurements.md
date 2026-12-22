# 移行検証の観測結果

2026-12-22 JST ・ [実行時刻、コミット、個別ジョブの秒数](../evidence/migration-runs.json) ・ [試験の判定基準](cutover.md)

## P11 の判定

開発先の集約を推奨する。根拠は方針の反映漏れ防止と、同じ候補への試験・失敗・復帰の集約。処理速度の向上は立証できていない。実運用の結果と次の再計測は [#3](https://github.com/Immutive/Immutive/issues/3) に残す。

| 比較項目 | マルチレポ | モノレポ | 解釈 |
|---|---|---|---|
| Immutability の開発試行 | 6件で149.72秒、35コール | 6件で151.23秒、38コール | 合計では1.51秒増加。個別の対差の中央値は1.07秒短縮。小標本 |
| 初回合格と試験 | 6/6、278実行 | 6/6、278実行 | 同じ課題で観測した範囲 |
| 同じ改訂を反映する PR | 過去7組は14件、統合時差の中央値94秒 | 更新計画は7件、同一コミットで2製品に反映 | 単一 PR 化は試算。監査と反映タスクの実切替前 |
| 基準の検査コスト | 2製品の2実行で2,322ジョブ秒 | 4製品とサイトを含む31ジョブで3,286ジョブ秒 | 対象の違う総額。日常開発の増減率には換算できない |

再計算は `python3 eng/assessment.py`。[検査拡張時の記録](../evidence/parity-runs.json) は [a1f765b](https://github.com/Immutive/Immutive/commit/a1f765b0ad1b45d15ab4f731164fca4045ef7e5d35b03455bef06ad43a28f5ab) で実行した PR の8ワークフロー。経過394秒、実行した31ジョブは全件合格。PR で省略した外部照合は [push](https://github.com/Immutive/Immutive/actions/runs/51069365877) で実施。過去の再試行分や push の秒数はこの総額に含めない。

- [StructuralView](sv-parity.md) は旧サイト日英各715宣言と64例、86ガイド、WinForms と WPF の1万行で操作・失敗後の復帰を確認。[初回](https://github.com/Immutive/Immutive/actions/runs/51068086405) の Windows 2件は改行変換で PDB と不一致。変換を止め、Git の元の内容で[再検証](https://github.com/Immutive/Immutive/actions/runs/51069380378)して全7件成功。
- [ValueCollections](vc-parity.md) は API 基準1.0.0、配布済み1.0.2の所有者・署名・内容と利用例を確認。旧版と同じバージョン表記の移行候補は別物。Linux と Windows の別ビルドで9項目中8項目に差があり、1候補を両環境で検査する方式へ変更。
- [統合検証](https://github.com/Immutive/Immutive/actions/runs/51069380257) は Invariants 0.4.0 と一時生成の0.4.1で6条件に成功。統合サイトは日英639 HTML、24,430内部参照、725ファイル、19,276,396バイト。既存サイト併用版は8ファイル、14,053バイト。製品単位の復帰、検索、日英と2画面幅を確認。[実ホスト](https://github.com/Immutive/Immutive/actions/runs/51069380408) は旧8経路と転送先がすべて200、組織ルートと /Immutive/ は404。

## 拡張前の観測

4製品の分離検査と統合サイトの復旧は実行できた。**旧 CI との完全な同等性、開発サイクルの短縮、人の読解時間の短縮はまだ確定できない。** 以下は移行先で検査を追加するたびに採った単回値で、同一コミット全体の一括実行値ではない。

| 実行 | 成功ジョブ | 経過秒 | 延べジョブ秒 |
|---|---:|---:|---:|
| [旧 StructuralView Verify](https://github.com/Immutive/StructuralView/actions/runs/50932236311) | 11/11 | 391 | 2089 |
| [旧 ValueCollections CI](https://github.com/Immutive/ValueCollections/actions/runs/50930002521) | 3/3 | 263 | 233 |
| [4製品の判定とテスト](https://github.com/Immutive/Immutive/actions/runs/50965044389) | 9/9 | 217 | 713 |
| [StructuralView 品質](https://github.com/Immutive/Immutive/actions/runs/50965764880) | 6/6 | 170 | 581 |
| [ValueCollections 互換性](https://github.com/Immutive/Immutive/actions/runs/50965896661) | 1/1 | 127 | 125 |
| [StructuralView 新サイトの再ビルド](https://github.com/Immutive/Immutive/actions/runs/50966088256) | 1/1 | 267 | 243 |
| [統合候補・サイト復旧・ブラウザー](https://github.com/Immutive/Immutive/actions/runs/50966388360) | 1/1 | 137 | 118 |
| [共通方針・移行元・判断待ち](https://github.com/Immutive/Immutive/actions/runs/50966088342) | 2/2 | 32 | 17 |

経過は Actions の作成から最終更新まで。延べジョブ秒は各ジョブの開始から終了までを合計し、課金係数は含めていない。旧2実行は合計2,322ジョブ秒。移行先の成功例6実行は合計1,797ジョブ秒。新たに Immutability や統合プレビューがある一方、既存検査に未移植部分がある。失敗や試行を含めた総費用や短縮率を表す値ではない。並列実行の経過時間は足さない。

## 実パッケージとテスト

- StructuralView は Windows と Linux の .NET 10 と 11 で各18本、49利用場面。Linux で両ターゲットのプロジェクト参照 Native AOT、追加でカバレッジ、ミューテーション試験、形式検証、性能を確認。新サイトで日英各50例、コードへのリンク322パス、デスクトップとモバイルを検証。
- ValueCollections の .NET 10 は両 OS で各795件、別の Windows ビルドでは .NET Framework 4.8 の512件に成功。4.7.2 はコンパイルのみ。Linux と Windows の nupkg が同一バイトとは認定していない。
- Immutability は各構成124判定の試験で偽陽性・偽陰性・ルール誤りが各0件。この例集合の外への保証は含まない。Invariants の生成と編集の検査はnet10.0 と net11.0、両 OS で成功。
- 9候補を個別の製品単位に分割して内容を検査し、4製品の利用例を外部ソースなしの利用側で実行。Source Link は13モジュール・276文書を Git と照合。候補の報告は20ファイル。既存公開版と再ビルドした同じ版番号の候補を分離した。未確認の品質項目は残る。[品質情報の意味](../assurance/README.md)
- 旧アーカイブと品質情報を含む統合プレビューは HTML 638件、内部参照22,209件、721ファイル、18,193,531バイト。この実行での再生成・復元は同じ入力で差分0。後続の検証では一時コピーで異なる変更を2製品に加え、片方だけを戻す[復帰試験](../portal/rollback.py)を追加。日英の幅390px・1,280px、旧URL 8件と Playground の起動を Chromium で確認。
- [初回失敗](https://github.com/Immutive/Immutive/actions/runs/50965425353) では未対応のクエリがデモ初期化後も残ると仮定し、[再試験](https://github.com/Immutive/Immutive/actions/runs/50965896481) ではトップと Playground の選択肢を混同した。転送リクエストと表示状態を分け、実際の選択値を使って [再確認](https://github.com/Immutive/Immutive/actions/runs/50966388360) した。製品の実装や公開サイトは変更していない。

## リリースと保持

- [共通側の固定版](https://github.com/Immutive/.github/tree/e4a216004a6e5ec81acdafd1b7f1d62b0cfd08d2/tools)で RC 関連のオフライン試験24件が成功。現行の [対象リポジトリ検査](https://github.com/Immutive/.github/blob/e4a216004a6e5ec81acdafd1b7f1d62b0cfd08d2/tools/rc_delivery.py) は Immutive/Immutive を4製品とも拒否する。許可設定は変更していない。
- `python3 eng/rehearse_retention.py ../.github` はハッシュを固定した集計処理を使い、Immutability をメモリ内で追加。4製品×9、10、11、12世代の16ケースを試験。12世代なら古い2世代分、合計18ファイルを候補として識別。レジストリへの接続・登録・削除は行わない。実際の空き容量、公開権限、保護すべき依存版は切替時に確認する。

## 次に比較する範囲

検査拡張後は最初の同種10件を対象に、変更種別を揃えて実行待ち、再試行を含む延べ時間、初回合格、見逃し、手戻り、判断待ちを確認する。実際の異版依存・配布後の検査と品質報告は該当する版が用意された時に更新する。公開・権限の判断は [正式移行の実施判定](transition.md) に従う。

旧 [40件の変更](../evidence/changes.json) を再生すると、20件で ValueCollections、20件で StructuralView と Invariants を選択した。延べ60製品分の検査選択。共通変更 [7組](../evidence/policy-pairs.json) を束ねると参照単位の試算は40件から33件になる。[人の理解と判断に関する評価方法](understanding.md)に従い、実際に人が読んだ数や時間は別に扱う。
