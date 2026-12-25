# Configuration Editor の保存履歴を測る

[結果と採否](report.ja.md) ・ [実行コード](Replay.cs) ・ [共有候補](Cache.cs) ・ [独立照合](Acceptance.cs) ・ [測定コード](Measurements.cs)

## 再現

[Configuration Editor](../../../../examples/ConfigurationEditor/README.ja.md) のプロジェクトを直接参照する。internal の `Documents` と `Revisions` はアプリの [Documents.cs](../../../../examples/ConfigurationEditor/Documents.cs) をそのままリンクしてコンパイルする。既存の [Settings.Accept](../../../../examples/ConfigurationEditor/Model.cs)、生成された編集セッション、JSON の検査・復元と保存履歴の実装を使う。研究コードからアプリの非公開フィールドには触れない。

実験ルート `docs/experiments/interning` から、SDK 10.0.405、.NET / ASP.NET Core 10.0.16、Debian 13 linux-x64、Xeon Platinum 8573C で実行。共有環境で CPU 2〜4 に制限し、性能測定同士は並列実行しない。通常の NuGet 復元を利用できる。実測時はローカルの既存パッケージキャッシュを使用した。SDK の Source Link が64桁のリビジョンを扱えないため、実験用ビルドに限りリポジトリ照会を無効化した。

```sh
dotnet build history -c Release -m:1 -p:EnableSourceControlManagerQueries=false
dotnet ../../../examples/ConfigurationEditor/bin/Release/net10.0/ConfigurationEditor.dll --check
app=history/bin/Release/net10.0/History.dll
dotnet "$app"
export DOTNET_gcServer=0 DOTNET_TieredCompilation=0
dotnet "$app"
taskset -c 2-4 dotnet "$app" measure /tmp/history.csv
taskset -c 2-4 dotnet "$app" followup /tmp/followup.csv
taskset -c 2-4 dotnet "$app" prefixes /tmp/prefixes.csv
```

- [主試験](history.csv) は21条件・219行。測定コード `8fa860f`。周期2と単発では Last8、Last21、Last22 を省いた。
- [別プロセスの追試](followup.csv) は `b8951d6`。主試験のうち32行で再出現間隔2・8・20・21の編集と読込を再測定した90行と、混在操作128保存の12行。主試験の判定とモデルは共通。
- [混在操作の経過](prefixes.csv) は `82afa78`。同じ操作列を16保存刻みで112保存まで再生した84行。各時点で新しい接続から開始。前回の測定用 GC が次の時点に影響しない。上のコマンドは最終版で3種類とも実行可能。

## 入力と正解

すべて合成設定。実利用者のログは使用していない。各キューの割当は1、上限64。2行では名前12文字、32行では最大の40文字を使用。行数と文字列長を同時に変えた。現在の設定と同じ値を保存しても履歴を増やさない。成功した `Apply` の通し番号の差を再出現間隔 d とする。A、B、A の d は2。Undo、Redo、無効入力、同じ値の再保存では進めない。直近20件の変更と現在の1件を保持する。アプリ固有の初期設定は保存番号に入れない。

| source | 操作 |
|---|---|
| Edit | 最初の1件は JSON 読込。`BeginEdit` と `EnableHistory(40)` の後、最小稼働数を変え `CommitAsync` で保存。最小値は1〜dを反復 |
| Rename | 同じ手順で1行目の名前を2種類に切り替える |
| Import | 最小稼働数が異なる版2のファイルを `Documents.Import` で毎回復元。d=0 は全件で別の名前を使用して再出現なし |
| Same | 2件を読み込み、同じ2つの Settings インスタンスを交互に投入する対照。Fresh 系で新規読込と分類するのは最初の1保存のみ |
| Mixed | d=−1 は混在を表す。JSON 読込と最小稼働数の編集を1組とし、最大64組。4組ごとに次の読込前に Undo と同値の再保存を試し、交互に Redo または別の保存に分岐。128保存で Undo 15回、無変更15回、Redo 8回、分岐7回 |

入力準備で保持するのは JSON バイト列。試行間で設定オブジェクトを共有しない。各方式の結果を通常の `Revisions` と比較し、保存値を端から端まで移動して版2の書出バイト、プールの3整数、各行の ID・名前・割当・順序を確認する。操作直後の配分計画と再計算回数も比較。別途、拒否、順序変更、分岐、上限、別接続、参照の寿命を検査する。検査用の履歴移動は測定外。

## キャッシュの寿命

すべて接続ごとに独立。生成・検証の後で `Settings` 全体を照合する。この型は sealed で、受理した値の `ValueArray` の比較器は共通。既定の等価性が全構築状態の一致と対応する場合に限る。別の型にこの前提を移さない。

- Off は通常の `Revisions.Apply`。ほかの方式では検索前に現在値との一致も調べる。無変更なら登録せず Redo を維持する。保存時には `Apply` 自身の等価性検査も実行する。この追加負担を含む。
- LastN は最後の N 保存の参照を循環配列に入れて走査する。同じ値も1保存として進める。Undo や分岐で既存の枠は消去しない。LRU や壁時計による期限は試していない。
- Session は `HashSet<Settings>.TryGetValue` の強参照表を接続終了まで維持する。Epoch21 は21保存ごとに次の保存で表を作り直す。Weak は既存の [厳密な弱参照 context](../core/InterningContext.cs) を使い、明示的な Trim はしない。
- Graph と Fresh は [前回の出現履歴](../selective/Store.cs) を再利用する。サイズ帯ごとの1,024枠に指紋を記録する。再出現時に登録し、64件中8件以上の再出現があれば次の64件は初見も強参照表に入れる。判定対象は行と名前の見積りが4 KiB以上のもの。Graph は毎回全行を数える過大評価の対照。Fresh は新たに復元する JSON だけを対象とし、編集で新しくなった1行などは対象外。Edit でも最初のファイル読込で履歴表ができる。
- Fresh20 は Fresh と同じサイズ基準で、該当する JSON を初見から直近20保存の配列に置く。ほかの保存も空枠で期限を進める。指紋表は使わない。選別と寿命の両方が違うので、寿命だけの効果は LastN 同士で比較する。

## 測定範囲と CSV の列

- 各条件・方式を1回準備し、順番を毎周シャッフルして11回。1接続を1スレッドで再生する。`nsPerSave` は接続作成を含む所要時間を保存件数で割った値の中央値。`nsRounds` は各周の値。`allocatedPerSave` はスレッドの割当量の中央値を件数で割ったバイト数。`gen0` は計時区間の回収回数合計。測定直前の明示 GC は除く。UI 描画、ファイル I/O、画面用の追加検証・ダウンロード用の毎回の書出は含めない。
- `hits` は既に同じ参照だった場合を除く、別インスタンスから既存代表への差し替え回数の中央値。`entries` は全 GC 後の物理枠の使用数。弱参照では回収済みの対象の枠も数える。`roots / rowsByRef / namesByRef` は別の再生で保存履歴からたどった設定、行、名前の参照別個数。キャッシュのみに残る値は含めない。特に Weak のヒット数と回収後の数は同時点の観測ではない。
- 時間と別に16接続を順に作り、共通の入力と計測配列だけを保持した基準から、全 GC 後の管理ヒープの差を測る。`bothB` は履歴＋キャッシュ、`historyB` はキャッシュだけを外した後、`releasedB` は全接続を外した後。接続ごとの再生用オブジェクトと現在の配分計画は含み、画面と下書きセッションは破棄する。各段階でコンパクションとファイナライザー待ちを3回行い `GC.GetTotalMemory(true)` を取得。3試行の中央値を16で割る。`bothRounds / historyRounds` は16接続分の生の差分3点。
- 値ごとの大きさを足すと同じオブジェクトを重複して数える。GC の到達可能性で測り、参照別個数と照らす。実質削減量は同じ操作・同じ時点の **Off の bothB − 対象の bothB**。対象の `bothB − historyB` は表と、その表でしか生きていない値の費用。プロセス全体の GC による揺れで小さな負値もあり得る。ネイティブ領域、ハンドル費用、ピーク、長時間稼働時の GC 頻度は含まない。
