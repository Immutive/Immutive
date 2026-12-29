# 4つの業務で、どこまで同じ復旧処理を使えるか

[English](README.md) · [研究 #401](https://github.com/Immutive/Immutive/issues/401)

1件の依頼を「受け付けるか判断し、外部に1つの操作を依頼し、結果を確定する」と表せる範囲で、4例とも同じ C# の実行・復旧処理を使えた。処理順が業務上決まっていれば、独立した5件の検査を32,768状態から36状態に絞れた。外部の動作が不明で安全に再送できない場合は、要確認で止まる。

## 装置から返事がないとき

このディレクトリで `dotnet run -c Release` を実行すると、[4例のデモ](Examples/Demo.cs) が動く。.NET 10 SDK のみでよい。例えば在庫8個から3個を払い出す。[業務関数](Examples/Business.cs) は実行してよいかと、実行に成功した場合の次の値を一度だけ定義する。

```csharp
public static class Device
{
    public readonly record struct Station(int Stock);
    public readonly record struct Release(int Units, bool GuardClosed);
    public readonly record struct Dispense(int Units);

    public static (Station Next, Dispense Effect, string? Error) Decide(Station state, Release input)
    {
        // The device still needs a physical interlock at the time of motion.
        if (!input.GuardClosed)
            return new(state, default, "open guard");
        if (input.Units <= 0 || input.Units > state.Stock)
            return new(state, default, "invalid quantity");

        var next = state with { Stock = state.Stock - input.Units };
        return new(next, new Dispense(input.Units), null);
    }
}
```

次は実験のアセンブリを参照するコンソールの `Program.cs` 全文。`DropNextReply` は外側の模擬装置が実行した後の応答を捨てる。呼び手は、送信結果が分からなくなったら保存記録から復元する。

```csharp
using Supported;
using static Supported.Device;

foreach (var contract in new[] { Guarantee.Keyed, Guarantee.None })
{
    var port = new MemoryPort<Station, Release, Dispense>(
        Keyed: contract == Guarantee.Keyed, DropNextReply: true);

    var start = Work<Station, Release, Dispense>.RunNew(
        ref port, 42, new Station(8), new Release(3, true), Decide, contract);
    if (start.Error != null) throw new InvalidOperationException(start.Error);

    var outcome = start.Status == Phase.Uncertain
        ? Work<Station, Release, Dispense>.Resume(ref port, port.Saved)
        : start.Status;

    Console.WriteLine($"Device ({contract}) {start.Status} -> {outcome}, " +
        $"writes={port.Writes}, last confirmed={port.Saved.Current}");
}
```

```text
Device (Keyed) Uncertain -> Done, writes=1, last confirmed=Station { Stock = 5 }
Device (None) Uncertain -> Review, writes=1, last confirmed=Station { Stock = 8 }
```

装置自身が依頼番号と動作を一体で記録するなら、同じ番号で再送しても動作は1回で済む。保証がなければ、実行の直前と直後でホスト側の記録が同じになる。`Review` 時点の8は最後に確認できた在庫。現物の残数は分からない。`writes` は実験者だけが見られる値で、再送の判断には使わない。

## 一度書くことと、外から与えること

| 業務 | C# の判断と外部への要求 | 実行側が必要とする条件 |
|---|---|---|
| Edit | 表の行番号から注文内のグループの明細を変更。予約額と兄弟行も含めて親の予算を検査し、版付きの注文を保存 | 同じ内容の再保存を成功扱いにでき、他者の更新を上書きしない |
| Device | 安全扉と在庫を確認し、個数を指定して払い出す | 動作時の実機側の安全確認と、永続的な重複防止 |
| Import | 位置が連続した3値を集計し、差分を加算 | 1回だけの加算を依頼番号で保証 |
| Report | 2表から支払い済みかつ出荷済みの件数が一意のときだけ発行 | 同じ母集団と版、同一の成果物を安全に再配置できること |

[入力と期待値](Examples/Fixtures.cs) と [境界検査](Checks/BusinessTests.cs) は検査用。規則は `Decide` に集約し、[共通部](Core) に業務名による分岐はない。変更前の業務状態は有効と仮定する。上書き時に版不一致を必ず返す保存先では、既に同じ結果を保存した場合の扱いを決める必要がある。

[#384](https://github.com/Immutive/Immutive/issues/384) と [#397](https://github.com/Immutive/Immutive/issues/397) の知見を、版の検査と2表の判定に使った。同じ4件中4件が支払い済み、2件が出荷済みなら両方は2件。支払い済みが3件なら両方は1件か2件で、原本が必要となる。母集団の同一性は入力元が保証する。総数と版の一致だけでは証明できない。

## 電源断をどう検査したか

1. `Ready` に依頼番号・入力・変更前後・外部要求・保証を一体で保存する。ここまで届かなければ、依頼元が同じ入力で再提出する。新規保存は空き枠への挿入だけを許す。
2. `Armed` を保存してから外部要求を実行する。再起動時にこの記録だけ残っていれば実行有無は不明。`Keyed` なら同じ番号、`Overwrite` なら同じ値で再送し、`None` は `Review` で止まる。
3. 外部での確定を確認してから `Done` を保存し、次の状態を有効にする。実行中の例外時は古いカーソルを捨てて最新の保存記録を読み直す。`Uncertain` のまま再び応答を失えば、その後の復旧が必要になる。

[Lane](Core/Lane.cs) は各ステップで止められる。[Work](Core/Work.cs) は新規専用の経路と復旧経路をまとめて進める。ホストが直列に受付を制御し、`RunNew` は新しい枠だけに使う。再提出と復元には最新の記録を使う。コピーした古いカーソルの並行実行、依頼番号の再利用、壊れた記録や規則変更は範囲外。

[検査](Checks/Graphs.cs) は1例1件の正常入力ごとに任意の有限回の電源断と応答喪失を入れる。各保存と外部作用は不可分で、作用の有無はその前後の2状態で表す。外部実行回数は0・1・2回以上にまとめる。同じ段階と回数で実際の全データが一致することも確かめた。障害が止まり処理が再開したとき、全到達状態から成功するか、要確認まで進めるかを別々に検査した。[実行経路の照合](Checks/Equivalence.cs) は同じ保存記録からの呼出順と内容を、応答を受ける場合と失う場合で比較する。

[380遷移](evidence/graph.csv) と [20判定](evidence/verdicts.csv) を [Python の独立検査](oracle.py) と照合した。`safe` は未実行の成功と禁止した重複がないこと、`complete` は回復後に必ず Done に着くこと、`quiescent` は Review も終点として認めた場合。`Blind` は重複防止を誤って信用し、`Assumed` は不明な結果を成功とみなす。[短い反例](evidence/witnesses.txt) が示すように Done 到達だけでは安全と言えない。保証の選択は呼び手の責任で、任意の外部装置の性質は推論しない。

[別プロセスの試験](disk_test.py) では装置とホストに別ファイルを使い、受付前、Ready 保存後、Armed 保存後、実行後、Done 保存後で終了した。2種類の保証で計10回終了し、各2回再起動。8件は1回だけ実行して完了し、2件は安全に要確認で止まった。書込み途中の破損、実際の停電耐性、実機への送信は検査していない。

## サポート範囲と状態数

[受付規則](Core/Plan.cs) は未完了の有無と順序を実行時に検査する。[2台の例](Checks/AdmissionTests.cs) で拒否時に記録を作らず、復旧時にも受付制限を保つことを確認した。次は宛先が独立した Keyed の仕事を組み合わせ、1回の電源断でホスト全体が再起動する場合の[到達状態数](evidence/counts.csv)。

| 仕事の数 | 並行受付 | 同時に1件・順不同 | 同時に1件・順序固定 |
|---:|---:|---:|---:|
| 1 | 8 | 8 | 8 |
| 2 | 64 | 28 | 15 |
| 3 | 512 | 80 | 22 |
| 4 | 4,096 | 208 | 29 |
| 5 | 32,768 | 512 | 36 |

1件には未着手・完了と途中6状態がある。n件の並行受付は `8^n`、直列でも完了済みの組合せが残り `2^n + 6n·2^(n−1)`。順序固定なら完了済みが先頭から連続し、`7n + 1` になる。[実測](Checks/Products.cs) を独立な式と比較した。どの仕事を先に受けるか、待ち時間や処理能力が変わる。要確認の案件が後続を止めることもある。実際に許す順序で選ぶ。

回復後は完了までの残り手数の和が実行のたびに減り、未完了なら進める手が残ることを検査した。探索上限を1,000状態にすると5件の並行受付は判定保留となる。上限を超えた経路を仕様上禁止したことにはならない。表は検査時の状態数で、通常実行時にグラフは作らない。

## 手書きとの実行時間比

[手書きの直列コード](Checks/Measurements.cs) と共通の `Work` を同じ業務関数、Keyed の模擬ポート、3回の保存で比較した。正常系と、最初の応答を失い記録を復元して再送する場合。各欄は初回 / 別ビルドでの追試。1.00が手書きと同じ時間。

| 業務 | 正常 | 応答喪失と復元 |
|---|---:|---:|
| Edit | 1.142 / 1.131 | 1.153 / 1.105 |
| Device | 1.031 / 1.080 | 1.146 / 1.134 |
| Import | 1.048 / 1.072 | 1.026 / 1.040 |
| Report | 1.079 / 1.028 | 1.000 / 1.019 |

2回とも8条件中同じ5条件が手書き比1.10以下。編集の両経路と装置の復旧に差が残った。ステップごとの `Lane` は1.40〜1.84倍。3方式とも計測中の追加割当は0 B。初期化、デリゲート生成、探索、物理 I/O とプロセス起動は計測外。手書きは対象経路に特化しており、汎用の異常系を全て実装した場合の比較ではない。

.NET SDK 10.0.405、Linux x64、Release、段階的コンパイル無効、CPU 0。中間保存を消さないようポート呼出しをインライン化せず、1バッチ5万件。順番を交替し3回の準備後15組の時間比の中央値、さらに5プロセスの中央値を採った。[初回](evidence/costs.csv)・[生データ](evidence/samples.csv)・[追試](evidence/repeat/costs.csv)・[追試の生データ](evidence/repeat/samples.csv)。共有ホスト上の参考値。

## 再現手順

.NET 10 SDK と Python 3.12 でこのディレクトリから実行する。単体 ZIP は製品ソースを含まないので、2行目だけ `python3 -B verify.py --skip-purity` に置き換える。

```sh
dotnet run -c Release
python3 -B verify.py
python3 -B measure.py ./local-measurements
```

[Purity](check_purity.py) は [#396](https://github.com/Immutive/Immutive/pull/396) と [#400](https://github.com/Immutive/Immutive/pull/400) のソースで業務関数を受理し、時計を読み込む変異4件を PURE001 で検出した。独自のジェネリック戻り値が未対応だったため、名前付きの値タプルを使った。任意の C# の証明や、複数の外部作用をまたぐ取引は扱わない。
