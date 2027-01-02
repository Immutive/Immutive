# 入口の条件に必要な計算

[最初の検査](https://github.com/Immutive/Immutive/issues/626#issuecomment-8306941223) ・ [直接照会の追試](https://github.com/Immutive/Immutive/issues/626#issuecomment-8307016128) ・ [入力と前段の結果](https://github.com/Immutive/Immutive/blob/4b7c4e1f37b7a302e71980ffe84d879bfcdb38e793fdfce90208295c8e77f61f/docs/experiments/program-semantics/corpus/runtime-validation.ja.md) ・ [実装と証明義務](https://github.com/Immutive/Immutive/blob/3de03c245550ef8228f0a59dc85fcd5ecdfd03b0e6abc2d4412238df1c214842/docs/experiments/program-semantics/heap.ja.md#入力の存在とは別に最初の操作を保証する)。

対象は System.Collections と System.Text の全11画像、6,254入口。初期化済み・合法な閉じた束縛・直接入口の格納 CIL。以前の全体の反証とは別に、操作が成功する**十分条件**を調べた。条件を満たす入力の存在は未確認。条件だけから警告や反証を作らない。

## 独立の検査と範囲

新しい命令処理を実装する前に、Python で PE を読み、引数と定数の起源、位置、読書き、FieldDef / MemberRef のオペランド、明示引数の番号を導出した。配列への参照の格納、転送、分岐、未対応命令は越えない。成功候補は1,307問（読1,220・書87）。同じ命令接頭辞の規則を検査し、全問の実行可能性は判定しない。

|入口での条件|取得した問|
|---|---:|
|合法な入口に追加の条件なし|117|
|非 null の受け手または適切な管理アドレス|1,179|
|非 null の配列|9|
|要素のある適合ベクトル|2|

- 以前の準備済み照会2,000で同じ操作を反証に使えた512件と位置・読書き・フィールドが一致。残る795件（読739・書56）は以前の全体の未確認に重なる。うち MemberRef 571、FieldDef 213、配列11。2系列では459・336件。従来の有用率の分子には足さない。
- 局所要約の作業と追加照会を合わせて1入口256で1,277件、2,000で1,306件、1,000万で全1,307件一致。全入口での予算切れは173・2・0。うち条件の取得に影響したのは30・1・0件。最初の走査の後で同じ入力群・同じ答えを使い、直接照会を追試した。
- System.Text.RegularExpressions 06000270 は要約経由では上限2,000に対して2,096の課金で打切り。最後に拒否した課金も含む。直接照会は4で位置2の 040000E0 の読取りを確認する。有効な this を仮定する。後続命令やアプリからの到達については未確認のまま。
- 直接照会は1入口8・256・2,000のどの予算でも全1,307件一致。他の入口での予算切れは9・0・0件。照合した正例での最大の直接費用は6。8は初回の費用を見て選んだ値。独立した未知の集団への性能保証はしない。条件の有無、命令位置・種類、オペランド、引数について、不足も余分な成立も比較用の十分な予算で0件。
- 旧来の証人と論理費用を含む別11画像の37,524行は前回と一致。44画像の145,216行も一つ前の版とバイト一致。引数を添字0とみなす、別の受け手を this とする、インスタンスの引数番号をずらす、空配列を許す、MemberRef の種別を取り違える5変異を個別に検出した。

## 同じ問いの費用

SDK 10.0.405、Linux、DOTNET_PROCESSOR_COUNT=2。2,000の同じ総予算で、画像ごとに新しいセッションを用意して各入口を1回ずつ照会する。画像準備とファイル出力は区間外。要約経由は局所要約と条件の両方を含む。両方式の最初の1巡を捨て、順序を入れ替えて4巡。全50,032件を未計時の結果・論理費用と再照合。初期コンパイル、GC、共有環境の負荷の影響は残る。

|方式|1巡の論理費用|1巡の計時合計 ms|p50 µs|p95 µs|p99 µs|1巡のスレッド割当 MB|
|---|---:|---:|---:|---:|---:|---:|
|局所要約から|356,358|392〜1,020|13.59〜16.80|119.59〜768.16|1,258.82〜3,160.58|78.42〜78.94|
|直接|19,413|358〜698|7.49〜7.69|78.39〜133.11|1,100.18〜3,242.54|31.69〜31.91|

直接照会で本体のキャッシュは0。既に要約を持つときの追加費用にはこの表の局所要約作成費はかからない。1巡目の合計は局所要約537 ms、直接562 ms。p99 の最大も直接照会が上回る。中央値や費用の差だけで常に速いとは判断しない。

## 再現

前段と同じ `$WORK/check_netstandard.py` を置く。測定したソースとここで使った検査は同じ検証ブランチにある。対象を実行しない。

```bash
export PYTHONPATH="$WORK" DOTNET_PROCESSOR_COUNT=2
dotnet build -c Release
tool=bin/Release/net10.0/Corpus.dll
dotnet "$tool" --storage-runtime "$DOTNET_ROOT" >"$WORK/runtime.tsv" 2>"$WORK/prep.log"
python3 -B guard_reference.py "$DOTNET_ROOT" "$WORK/runtime.tsv" >"$WORK/guards.tsv"
dotnet "$tool" --storage-guards "$DOTNET_ROOT" >"$WORK/summary.tsv"
dotnet "$tool" --storage-direct "$DOTNET_ROOT" >"$WORK/direct.tsv"
for mode in summary direct; do
    python3 -B check_entry_access.py "$DOTNET_ROOT" "$WORK/guards.tsv" "$WORK/$mode.tsv" "$mode"
done
dotnet "$tool" --storage-entry-cost "$DOTNET_ROOT" >"$WORK/cost.tsv"
python3 -B check_entry_cost.py "$WORK/summary.tsv" "$WORK/direct.tsv" "$WORK/cost.tsv"
```

期待値、要約経由、直接照会の SHA-256 は順に `63a1f9b5c18dd6fcc8e59ae90faa0262b6edf063c558f5afc7ff100a9c114009`、`9b50492fe126179910c39d77e221c00d3bbfe116248cabb7134bc5b9cd91ad0f`、`892a93f026dfa023d558fb53e0eadacbf02dd7fcf4443ea5468b5bc36be80c87`。
