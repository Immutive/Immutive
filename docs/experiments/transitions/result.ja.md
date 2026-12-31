# 禁止操作と失敗した作用をどう検出するか（#263）

**現行の StateMachines を維持し、新しい遷移定義・探索 API は追加しない。** 実行用の `Step` から拒否を含むグラフを作り、独立した期待と照合できる。計画を作っただけでは呼出側の状態が進まない点にも価値がある。手書きでも同じ分離は可能で、小さな有限機械の実行では最も低コストだった。

比較元は [main cc902270](https://github.com/Immutive/Immutive/commit/cc9022704250f3f3d8a4c01ff6df9f8f68ad3e599f8396d8eb980102549a0db6) の StateMachines 0.1.0-rc.3。共通方針第27版に従い、採否では必要な受理、拒否時の不変性、誤った作用と再開手順を優先した。実行の速さと探索の負担は別に測った。比較先は NuGet の [Stateless 5.21.0](https://github.com/dotnet-state-machine/stateless/tree/56bc787b89bcba368abfc0ea377ad20fad66b233) と [StateSmith 0.22.2](https://github.com/StateSmith/StateSmith/tree/0c32be37bf4d4fee5499780a5ef37a7996c192f9)。両方 Apache-2.0。復元版とハッシュは各プロジェクトの packages.lock.json に固定した。

## 比較した契約

在庫は初期値0、上限2。入力は整数 −3〜3 の7種類。0と範囲外になる増減は拒否し、在庫と外部処理を変えない。受理時は数量を一回だけ記録する計画を返す。4方式を共通の単一スレッドのセッションに適合させた。正常な自己遷移がないので、Stateless と StateSmith では状態変化で受理を判定できる。作用は送信せず、計画の回数と符号付き数量を観測する。拒否理由の文字列、履歴の保存、外部システムの実行保証は比較しない。

[独立表](Compare/Domain.cs) では入力に対する各状態の行き先を列挙し、作用量は前後の差から求める。実装から表を生成していない。手書きと既存製品では算術ガード、Stateless では `Permit` と `PermitIf`、StateSmith では [PlantUML](Generate/Stock.plantuml) のガードと action を用いた。[検査](Compare/Checks.cs) は公開操作の再生だけで各セッションを復元する。途中の状態を直接書き換えない。

- 通常は3状態、21遷移（受理6、拒否15）。どの状態からも空に戻れ、満杯へは +2 の一手。満杯から +1 で在庫3に至る誤ったガードを各実装に入れると、最短列は +2 → +1。宣言された辺だけでは判定できず、ガード評価が要る。
- 現行の `Explore` でも同じ21遷移と到達性を確認。入力から +1 を除くと壊れた実装も探索完了、越境なしになる。状態数上限2では満杯到達は `Inconclusive`。別に `isValid` を付けると誤った越境提案を拒否し、在庫2を保持、`Effect` の取得も拒んだ。
- [#538](https://github.com/Immutive/Immutive/issues/538) の全拒否・取消不能と [#564](https://github.com/Immutive/Immutive/issues/564) の作用・拒否履歴の差を同じ基準で他方式にも試した。各方式で9種のうち正常列 +1 → +1 → −2 の受否と状態で2種、到達した全遷移の受否と状態で4種、作用量と回数も含めて8種、直前の拒否を記憶した6状態42遷移で9種を検出。拒否直後だけ数量を誤る反例は −3 → +1。現行の履歴付き `Explore` も同じ最短列を返した。[全検出行列と反例](data/checks.txt)。
- ガード以外の8種は共通の観測境界に入れた異常。検査の感度を比較するためで、各ライブラリに9種類の不具合があるという意味ではない。同じ状態と観測履歴が今後の振る舞いを決定する前提での有限探索。任意の隠れた履歴や無限入力の証明には使えない。

## 失敗時に残った状態

全方式で、検査済みの履歴を別セッションに再生してから候補を作ると、未送信が確定した失敗6件全てで元の状態を保持し、同じ計画を再取得できた。拒否15件の計画は0件。これは履歴を再生する側の実装負担を伴う。

さらに在庫0で +1 を処理中に `IOException` を発生させた。手書きの `Plan` と現行 `Step` では計画を確定する前に失敗させると在庫0のまま。比較用に同期処理をコールバック内で失敗させると Stateless の `OnTransitioned` では既に在庫1、StateSmith の遷移 action では退出後かつ次状態への進入前の `ROOT` だった。後二者は **コールバックにロールバックを期待した場合の反例**。フックの位置が違うので同等保証の性能比較には含めない。外部操作は計画として返し、確定を分ける。送信後の応答喪失はこの再試行の対象外で、既存の回復契約を使う。

## 費用

共有 Linux x64、Debian 13、Xeon Platinum 8370C、CPU quota 4、SDK 11.0.101、.NET 10.0.16、Release、階層コンパイル無効。2回暖機後に順序を回転・反転し12組測定。表はバッチ平均の中央値で、時間 ns / 当該スレッドの割当 B。構築はセッション作成と最初の +1、定常は6操作の全受理列または12操作の受理6・拒否6の列。実行列は毎回空に戻る。探索は21遷移を再生・全照合する1回。CLI 起動、生成・ビルド時間、送信、異常系は時間外。

|方式|構築＋初回|全受理1操作|混合1操作|再生探索1回|定義・接続の非空行|
|---|---:|---:|---:|---:|---:|
|[手書き](Compare/Hand.cs)|13 / 24|6.7 / 0|6.9 / 0|1,087 / 872|17|
|[現行](Compare/Existing.cs)|56 / 160|33.5 / 0|31.6 / 0|4,125 / 3,728|23|
|[Stateless](Compare/Fluent.cs)|13,064 / 5,328|1,466 / 1,016|881 / 618|165,340 / 113,424|22|
|[StateSmith](Compare/Diagram.cs)|26 / 48|19.9 / 0|16.8 / 0|2,951 / 1,376|29＋図10＋生成指示12|

現行機械を構築済みとして `Explore` と `EveryStep` を直接使うと1,861 ns / 2,968 B。再生探索は全方式で各辺ごとに初期化し直すので、特に構築の高い方式には不利。直接の探索はこの負担もグラフと経路の手書きも省ける。混合の対手書き時間比は各組の中央値で現行4.91、Stateless 128.78、StateSmith 2.39。共有環境でばらつきが大きく、特に短い構築と探索の順位を一般化しない。[生データ](data/timing.csv)・[最小〜最大と対応する組の比](data/summary.txt)・[測定コード](Compare/Timing.cs)。

非空行は共通の観測型・検査・測定を除いたこの例の記述量。StateSmith はさらに291非空行の C#（11,896 B）を生成。生成器は比較実行用 DLL に不要。定員変更時に算術版は上下限と独立表を見直す。列挙版はこの実装では遷移の追加と表の見直しを要し、図は遷移の一覧を確認しやすい。別の定義言語や自動推論を追加する根拠は得られなかった。実際に可変機械の復元コストが検査の障害になる場合や、自己遷移を区別する必要がある場合は、スナップショットと明示的な受否を使う方式を再比較する。

## 再現

このディレクトリで .NET SDK 11.0.101、.NET 10 ランタイムとターゲットパック、Python 3 を使用。NuGet.org から復元する。生成コードは Compare/obj に出力し、手を加えずにコンパイルする。再実行結果は既存の生データとは別に保存する。

```sh
dotnet restore Generate --locked-mode
dotnet restore Compare --locked-mode
dotnet build Generate -c Release --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
dotnet Generate/bin/Release/net10.0/Generate.dll
dotnet build Compare -c Release --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
dotnet Compare/bin/Release/net10.0/Compare.dll > Compare/obj/checks.txt
diff -u data/checks.txt Compare/obj/checks.txt
DOTNET_TieredCompilation=0 dotnet Compare/bin/Release/net10.0/Compare.dll time > Compare/obj/timing.csv
python3 summarize.py
python3 summarize.py Compare/obj/timing.csv
```

引数なしなら保存済み data/timing.csv、引数ありなら再実行分を集計する。時刻と割当の完全一致は期待しない。
