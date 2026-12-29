# 保存と復旧の違いを最短の手順で再現する

[English](README.md) · [研究 #340](https://github.com/Immutive/Immutive/issues/340)

保存の返事を失うと、どちらも「要確認」と答えた。次に照会すると、一方は「保存済み」、もう一方は「再試行」と答えた。この 2 手を C# の実行結果から自動で見つけた。型検査を通る誤りを意図的に入れた例で、上限は 4 手。実際の注文は送信しない。

## 試す

.NET 10 SDK でこのディレクトリから実行する。外部パッケージは不要。`ForgetTicket` は応答喪失時に保存先の照会記録を消す非同期版。同期版と比較する。

```sh
dotnet run -c Release --project Demo -- find ForgetTicket
```

```text
Difference depth=4 pairs=139
shortest difference: LoseAck Lookup
first one-sided input: CancelParked
```

`LoseAck` の直後は、両方とも画面の確定値が 8（版 1）、下書き 30、保存先が 30（版 2）。続く `Lookup` で初めて答えが分かれる。コマンドはこの後、最短列を新しいセッションで再生し、両側の値と要求順を表示する。`CancelParked` は非同期の読み取りが止まっている間だけできる取消で、別に報告する。

許す操作を変えてから、正常な待機あり版の再保存も試せる。

```sh
dotnet run -c Release --project Demo -- find ForgetTicket CancelAck LoseAck Save Edit
dotnet run -c Release --project Demo -- find ForgetTicket CancelAck LoseAck Save Edit Lookup
dotnet run -c Release --project Demo -- replay Delayed CancelAck Save Lookup
```

1. 照会を許さなければ `MatchWithinBound`。指定した操作の 4 手以内に差がない。
2. 照会を加えると `LoseAck Lookup` が見つかる。
3. 保存後の応答時に取り消すと要確認。再保存は要確認のまま要求 0 件、照会で保存済みになる。待機は同期 0 回、非同期 7 回。

## 何を比較したか

[#333 の実験](https://github.com/Immutive/Immutive/tree/4c31e9eed7a2ef4cab470c0c46280446fbb156be90edeb8163347ca51248c7be/docs/experiments/multi-await)から [保存手順](Demo/Workflow.cs)と[生成器](Generator/DeriveAsync.cs)をそのまま使用。即時完了の `Inline` と実際に未完了になる `Delayed` は同じ生成コードを通る。貸出・読取・返却・貸出・書込・応答・返却の各所で、同じスレッド上で 1 回ずつ再開できる。[記録と誤りの挿入](Demo/Store.cs)はメモリ内のテスト用。正常版では書込時の版照合と反映が不可分で、返却後に遅れて書き込む要求はない。未確認の注文は一つまで。競合は別の注文が在庫を解放して版が進む場合に限定した。

[入力と観測](Demo/Session.cs)では保存と指定した割込みの組を 1 手と数える。同じ長さなら表の順を使う。実時間や await 数は手数に含めない。

| 操作 | 内容 |
|---|---|
| Save | 同じ注文を保存。未確認でも再度押せる |
| CancelAck / LoseAck | 書込後、返事の直前に取消／返事を喪失 |
| CancelWrite | 書込要求が保存先に届く前に取消 |
| RaceRead / RaceWrite | 在庫を読む直前／版を照合する直前に競合 |
| EditBeforeSend | 書込用の資源を借りるときに数量を 12 に変更 |
| Edit / Lookup / Refresh | 下書きを 12 に変更／操作を照会／読み直した版を受け入れる |
| CancelParked | 読み取りの未完了中に取消 |

各手で返事、確定値と版、下書き、要確認、保存先の値・版・他注文分、事象の順序を比べる。貸出と返却は実行後、読取・書込は取消検査を通過した時点、照会は保存先の入口で記録する。書込・照会には操作番号、下書きの世代、数量、期待版を含める。`Ack` は応答を返す直前を示す。照会と再読込は共通の同期操作。あらゆる I/O、例外、再起動やスレッドの競合は扱わない。

## 最短の手順を求める

1. [全列挙](Demo/Enumeration.cs)は長さ 1〜4 の全候補を毎回初期状態から両実装で実行する。指定の割込みが発生しなければその列はそこで終わり。片側だけなら到達できた側と手順を区別する。
2. [表の構築](Demo/Study.cs)は操作が完了し資源を返した時点で、残り手数・編集側と保存側の状態が等しいときだけ次の実行を共有する。照会記録、操作番号、下書きの世代、未確認の要求も含む。このキーと観測は人が定義した。以後の判断に使わない累積回数・時刻やバッファは復元しない。
3. [#334 の Observation.cs](https://github.com/Immutive/Immutive/blob/1b0cd0d8c7ae0c93bf360d3e1a764f776954e3d6079c684b343a16d5ecb605d8/docs/experiments/observation/Observation.cs) を[原文のまま使用](Demo/Observation.cs)。記録済みの表で、残り手数が同じ状態を、各操作の可否・出力・遷移先の分類が一致するまで分割する。最終手の結果は辺に残し、終端から先は調べない。
4. [比較](Demo/Comparison.cs)は 2 表の状態の組を幅優先でたどる。両側で可能で答えが同じ辺だけを延ばす。片側のみの辺が先に見つかっても探索を続ける。同じ組からの続きを再探索する必要はなく、最初の異なる出力までが最短。結果は差あり、探索打切り、片側のみあり、範囲内一致を区別する。比較の予算は訪問する組数で、表の構築費用は別。

## 検査結果

`dotnet run -c Release --project Demo` で[検査](Demo/Checks.cs)を実行する。[全出力](evidence/checks.txt)には各手の値と要求順も含む。各比較で 11 種類、16,104 候補。正常な待機あり版で両側に成立した 4,776 列はすべて一致。直前まで同じで末尾が非同期側だけに成立した列は 507 列。待機中の取消を除くと範囲内で一致した。予算 1 組での打切りは `Incomplete`。

| 意図的な誤り | 最短列 | 初めて見える差 | 手書き 2 例で検出 |
|---|---|---|---|
| IgnoreCancel | CancelAck | Verify / Saved | ○ |
| IgnoreConflict | RaceWrite | Conflict / Stale、後者は反映済み | ○ |
| ForgetTicket | LoseAck Lookup | Saved / Retry | × |
| UseDraft | CancelAck Edit Lookup | 両方 Saved、確定値 30 / 12 | × |
| DoubleRead | Save | 読取 1 / 2 回 | ○ |

全比較で、直接実行した各手と短縮前後の表の出力・可否、最短列が一致した。正常な同期版は 224 → 113 状態、待機あり版は 250 → 113 状態（終端込み）。比較する組は 223 → 112。画面だけで同じ深さの探索を打ち切ると `ForgetTicket` を、事象列を無視すると `DoubleRead` を見逃した。

[#336 の対応付け](https://github.com/Immutive/Immutive/blob/1b0cd0d8c7ae0c93bf360d3e1a764f776954e3d6079c684b343a16d5ecb605d8/docs/experiments/observation/Reuse.cs)を[操作列に応用](Demo/Refinement.cs)した。`ForgetTicket` で照会を除く 10 操作から全 11 操作に広げると 100 → 146 状態。旧操作だけで到達した旧分類のうち 14 個は新分類が一意に決まらない。例えば応答時の取消と応答喪失が別々になる。新たな操作で到達する状態もあるため、差の 46 が曖昧な分類数とは限らない。

## 検査の費用

[手書き](Demo/Examples.cs)は取消と競合の各 3 手を両実装で独立の期待値に照合。全列挙は表との照合を外して計測。record は両表の構築、minimize は両表の短縮、query は構築済みの表の比較、build は構築から比較までを通して測った。Raw は同じ状態の実行を共有し、Small はさらに #334 で短縮する。各行を個別に測ったので中央値は加算できない。

| 方法 | Delayed µs | B | ForgetTicket µs | B |
|---|---:|---:|---:|---:|
| hand | 12.855 | 9,992 | 11.900 | 9,992 |
| enumerate | 141,743.423 | 86,163,552 | 140,596.451 | 86,107,600 |
| record | 12,605.324 | 8,951,680 | 10,623.629 | 9,587,144 |
| minimize | 6,215.153 | 581,464 | 7,240.421 | 633,624 |
| queryRaw | 369.988 | 32,976 | 392.505 | 33,080 |
| querySmall | 210.493 | 15,336 | 222.744 | 15,440 |
| buildRaw | 12,372.039 | 8,984,915 | 12,428.273 | 9,620,483 |
| buildSmall | 19,296.896 | 9,548,480 | 21,201.785 | 10,236,467 |

一度の比較では Raw が有利。短縮で比較自体は軽くなるが構築費用が増える。既知の 2 例だけなら手書きが最も軽い。数値は検査の費用で、生成した保存処理そのものの速度は #333 で測定した。

空行を除きコメントを含む C# は手書き 26 行、全列挙 61 行、比較 132 行＋再利用した最小化 111 行。操作・観測・復元の共通部分は Session 151 行、表への接続と再生は Study 30 行。保存側の記録や試験用の誤り、検査・計測用のコードは別で、ファイル別の内訳を再計算できる。

## 再現条件と限界

Linux x64、Xeon Platinum 8573C、SDK 10.0.405、.NET 10.0.16。ウォームアップ後に順を回し、2 プロセス各 8 バッチの 1 比較当たりの中央値を記録した。割当は同一スレッドで計測。共有環境での一例。[測定](Demo/Measure.cs)・[生データ A](evidence/a.csv)・[B](evidence/b.csv)・[集計](summarize.py)。CPU 2 が利用できない場合は固定先を変更する。

```sh
export DOTNET_TieredCompilation=0
dotnet build Demo -c Release
assembly=Demo/bin/Release/net10.0/Demo.dll
dotnet "$assembly" > checks.txt
cmp checks.txt evidence/checks.txt
taskset -c 2 dotnet "$assembly" bench > a.csv
taskset -c 2 dotnet "$assembly" bench > b.csv
python3 -B summarize.py a.csv b.csv
```

固定初期値とこの操作集合での有限の結果。両側に同じ不具合があれば比較だけでは検出できない。未対応の割込みも 5 手目以降も保証しない。既知の差を少ない回帰試験で再検出する問いは [#345](https://github.com/Immutive/Immutive/issues/345) に分けた。
