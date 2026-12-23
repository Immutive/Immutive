# 2026-12-22 の開発時間基準

[StructuralView #284](https://github.com/Immutive/StructuralView/pull/284) と [ValueCollections #101](https://github.com/Immutive/ValueCollections/pull/101) までに main に統合された各20件を [history.json](history.json) に統合時刻順で収録。PR 作成前と統合後は対象外。PR の初回成功率、作業時間、待ち時間の原因、未統合案件を含む全体の性能はこの集計から推定しない。

| 製品 | PR 作成から統合までの中央値 / P90 | 方針関連6件の中央値 | 最終 HEAD の主要 CI 中央値 | 全ジョブ時間の和の中央値 |
|---|---:|---:|---:|---:|
| StructuralView | 504.5 / 1,049 秒 | 425.5 秒 | 399.6 秒 | 2,049.8 秒 |
| ValueCollections | 330 / 774 秒 | 312 秒 | 274.7 秒 | 262.6 秒 |

- P90 は昇順18番目。各 PR のタイトルに含む語を「共通開発方針」→「品質」または「増分ビルド」→「共通開発手順」→「正式」または「NuGet.org」の順に照合し、`policy`、`quality`、`guide`、`release`、その他を `other` とした。方針関連でも変更範囲は一定ではない。
- 1コミットと複数コミットの PR 時間中央値は、StructuralView が435.5秒（12件）と859秒（8件）、ValueCollections が318秒（17件）と774秒（3件）。規模・変更内容が異なるため、複数コミットを手戻りと判定しない。
- 最終 HEAD の pull_request 実行は Verify 20件・CI 20件の全280ジョブが成功した。途中までの履歴から、重複を除くと別に成功4、キャンセル14、失敗4実行を確認。失敗は [#262 初回](https://github.com/Immutive/StructuralView/actions/runs/50720009031)・[同 PR 後続](https://github.com/Immutive/StructuralView/actions/runs/50722641821)、[#99](https://github.com/Immutive/ValueCollections/actions/runs/50899197001)、[#84](https://github.com/Immutive/ValueCollections/actions/runs/50022650975)。キャンセルと失敗は別に数えた。

## 並列化の試算

同じ検査を並行実行し、処理時間・開始時刻・他のジョブ・前後の待機が変わらないと仮定。競合、追加準備、失敗時の挙動は本番の検査で別途確認する。数値は実測した改善率ではない。

- StructuralView の最終終了は Windows の contracts が12件、Linux の contracts が4件、site が4件。両 OS の SDK 別区間を同条件で取れた15件で、SDK 10・11の導入例を並列実行し、続けて利用例を SDK 別に並列実行する場合を試算。各 OS で導入例の短い方と利用例の短い方を合計し、ジョブ終了から全体終了までの差を足す。この2値と `unaffectedMs` の最小値が全体の短縮量。中央値44.7秒、各案件の CI 比の中央値10.8%、PR 時間比6.4%。3件は site が最後のため短縮ゼロ。#257〜261 は同じ区間を切り出せず除外。
- ValueCollections は20件とも verify、legacy、release-preflight の順。Windows の .NET Framework と Native AOT の短い方を短縮量とすると、中央値45.7秒、各案件の CI 比の中央値16.6%、PR 時間比13.8%。

## 再集計のための定義

PR URL のリポジトリに `/actions/runs/{run}` を付けると実行記録を参照できる。`opened` と `merged` は UTC、`seconds` はその差。各最終 HEAD に対する主要ワークフローの各ジョブログで先頭と末尾の時刻をミリ秒に切り捨てた。

- `beforeMs` は PR 作成から最初のログまで。先行修正や実行を含む。`ciMs` は最初から最後のログまで。`afterMs` は最後からマージまで。全件で3値の和が PR 時間に一致。`runnerMs` は全ジョブのログ区間の和で課金時間とは異なる。`last` は最終終了ジョブ。
- `jobs` は主な3ジョブの [ジョブ ID, 経過 ms, 終了から全体終了までの ms, 以下は該当区間の ms]。site は Blazor、サイト。legacy は .NET Framework、Windows Native AOT。windows / linux は contracts の検査、デスクトップ検査（対象外は null）。各ステップの開始から次の開始までを計測。
- windows / linux の末尾4値は、取得できた場合の SDK 10・11の導入例、SDK 10・11の利用例。実パッケージの Source Link 照合終了から SchemaSources の完了2回、各 SDK の利用例と付属手順の照合完了2回までのログ間隔。`unaffectedMs` は contracts 以外で最後に終わったジョブから全体終了までの差。
- `previous` は PR のコミット数を上限に最終 HEAD の第1親を遡った同名ワークフローの実行 ID と結果。最終 HEAD と重なる2回を除外、別実行を確認できない3コミットは欠測。時系列の補足であり、強制更新前や再実行前の全履歴と PR への帰属は未確認。
