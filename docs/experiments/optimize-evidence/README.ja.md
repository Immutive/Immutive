[English](README.md) · [研究 #444](https://github.com/Immutive/Immutive/issues/444) · [前回の比較 #440](https://github.com/Immutive/Immutive/blob/e019cea906d612b67625a7aa69898f3ec46cad00966bbaa615ee40f9d2c65479/docs/experiments/optimize-contracts/README.ja.md)

# 単価を変えただけで、速度表を読み直す必要はあるか

[既存の工場エディター](../../../examples/FactorySimulator/Editor.cs)で速度を120にした後、単価を40円にする。速度表は別配列に作り直される。直前に確定したモデルから、単価だけが書き込まれたと確認できれば、表の新旧比較は不要だった。日産52,800本のまま、電力費は1本約0.090909円になる。

## 手元で試す

.NET SDK 10.0.405、ランタイム10.0.16、Linux x64、Python 3、NuGet 復元を使用。冒頭2行だけで記録を再生できる。replay.html で5つの根拠を切り替え、工場の操作をたどる。実際に数値を変えるには `--edit` を使う。CPU指定は環境に合わせて変更または省略する。

```bash
cd docs/experiments/optimize-evidence
python3 -B report.py results.txt replay.html
set -e
for p in Trials Composition
do
  dotnet build "$p" -c Release -m:1 -p:EnableSourceControlManagerQueries=false -p:EnableSourceLink=false
done
app=Trials/bin/Release/net10.0/Trials.dll
dotnet "$app" --edit speed=120 price=40 other=85 end=1080 price=bad speed=100 price=45 undo redo
dotnet "$app" --check
dotnet "$app" --retained > storage.txt
dotnet Composition/bin/Release/net10.0/Composition.dll > plan.txt
for i in 1 2
do
  DOTNET_TieredCompilation=0 taskset -c 1 dotnet "$app" > "run$i.txt"
done
cat run1.txt run2.txt plan.txt storage.txt > mine.txt
python3 -B report.py mine.txt mine.html
```

`price=bad` のあとに `speed=100` としても表示は59,400本。続けて `price=45` と直すと速度の変更も有効になり54,000本になる。最終操作だけから単価の式に絞ると誤る。取り消すと保留状態に戻る。

## 5製品から何を得たか

[生成器](Compiler/Observe.cs)が既存のモデル、式、編集箇所を読み、[実行時の処理](Trials/Trial.cs)につなぐ。試作のビルド設定とセッションは必要。既存の製品・アプリのソース、計算式、検証規則を変更せず、依存一覧の入力も不要。Optimize α2への組み込みや配布はしていない。

| 根拠 | 工場での利用 |
|---|---|
| Immutability | 元の下書きと7種の行を取り出し実際のアナライザーで検査。不変な入力と直近の成功結果を対応付ける |
| StructuralView | 実際の `EditField.Set` 成功、セッションの所有、作ったスナップショット、検証・計算の対象を結ぶ。項目IDを毎回読む版と、既存の欄の対応からビルド時に決める版を比較 |
| ValueCollections | 直前に構築した工場の ValueArray と ValueDictionary を利用。設備ごとに使用中の製品の速度IDを引き、未使用の速度なら生産能力を維持 |
| Invariants | OperatingWindow の生成指定と規則を認識し、変更後のシフトに実物の TryCreate を適用。休憩の包含は別に検査 |
| Purity | [抽出した2規則と稼働分数の式](Compiler/Inspect.cs)を実物のアナライザーで検査。可変な静的状態・配列の対照で PURE001・IMM001 を確認。電力費は PURE002 なので元の順で再評価 |

工場は取得済みの根拠を32通りに制限した。単価・未使用速度・終了時刻・使用中速度を各8回変えると、不変性と編集情報で8回、索引を足すと16回、時間の規則と純粋性の両方を足すと24回、生産能力を再利用できた。厳密比較方式は4回。前回の単価と速度だけの32操作では参照だけで12回、厳密比較で24回（延べ32行比較）、自動も24回（0行比較）。

別の[生産明細](Composition/Production.cs)では属性・型・数量の上限・編集機能を変え、実際に32通りのソースを生成器・アナライザーに通した。28通りは全件、2通りは検査付き差分、2通りは上限から加算の安全性を確認できた。数量の二乗の合計は、全根拠ありで32編集のうち8回だけ差分更新。式の `row.Units` を `row.Station` に替えると24回に反転した。`Composition.dll --show` で生成コードを表示できる。数量の絶対値65,536までは int の最大件数でも long に収まる。65,537では非負性を利用し、検査付き加算で例外と更新順を維持した。

## 測定と限界

[全記録](results.txt)。履歴、検証、プレビューを含む Editor.Set の時間（µs/回）。通常・手書きも同じ呼び出し経路を通る。[手書き](Trials/Controls.cs)は変更箇所と業務規則を知っている。判定と時間計算は別実装で、セッション管理・結果の複製・配列の更新は共通。

| 条件 | 通常 | 厳密比較 | 自動 | 手書き |
|---|---:|---:|---:|---:|
| 前回の単価・速度 | 61.68 | 31.09 | 24.72 | 23.01 |
| 4種の混合 | 65.45 | 76.69 | 43.35 | 41.91 |
| 使用中の速度だけ | 62.66 | 67.68 | 73.36 | 69.98 |
| 4,096行の速度を1件編集後、単価のみ | 10,453 | 2,169 | 411.58 | 363.24 |
| 同条件、配列と変更行を複製 | — | — | 16.35 | 29.86 |
| 同条件、配列を共有 | — | — | 10.47 | 7.30 |

- 自動版は比較を省いても StructuralView の配列再構築とキー検査が残り、4,096行で117,524 B/回。[複製版](Trials/Copy.cs)は1行だけ編集済みと確認できた場合、速度変更時に位置を探し、単価変更時は配列コピーとその行の新規作成で37,484 B/回。共有版は4,644 B/回だが、配列と行の同一性を観測する呼び出し側には使えない。
- 現在と取り消し履歴80件の Working にある速度表の参照格納領域は通常・自動・複製で81配列、2,654,208 B、共有で1配列、32,768 B。配列ヘッダー・行本体・工場の索引・その他の履歴を除く。割当と保持量は別。結果と索引のキャッシュはセッション内で各1件。
- [計測](Trials/Bench.cs)は実行順を変え、慣らし後7組を2プロセスで採取。時間は14組の中央値、割当は各プロセスの計測スレッドの中央値2つの平均。短い経路は同じ操作列を反復。初期化、事前の速度変更、Web描画は除外。共有環境でばらつきが大きく、手書きとの順位は確定しない。RUN 行に条件、方式、組の操作数、ns/回、B/回、再利用・比較行・専用構築の各回数、検査値、7組の時間を記録。
- 生成した工場用 C# は4,229 B（既存の生成器と共通実装を除く）。未確認の版は通常処理に戻す。Trials を `-p:Review=false -t:Rebuild` 付きで再ビルドし `--expect-raw` で確認可能。前提は固定した3ファイル、同期・単一スレッド、時間変更は1ライン・1シフト。再利用の選択肢、数式の対応、検証を省ける条件は専用に実装した。未確認のコードの純粋性や任意の入力での高速化は保証しない。
- [回帰検査](Trials/CheckCases.cs)で、別の工場の計算が索引を上書きし135 kWhが225 kWhになる反例を追加。対象の入力の計算が成功した時だけ保存するよう修正。保留・訂正・履歴・並べ替え・貼り付け・外部更新・返却配列の変更など548遷移を10方式で照合した。次は、順序と変更行の根拠を生成側から直接渡し、複数行の編集にも新規参照を保つ方法を試す。

別ディレクトリで依存先のビルド後、Trials のみを `--no-restore -t:Rebuild -p:BuildProjectReferences=false` で再構築した。確認用の入力を外して21.09秒、付けて24.63秒。各1回で、生成器単体の追加費用は分離できない。
