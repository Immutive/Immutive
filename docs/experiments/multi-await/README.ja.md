[English](README.md) · [研究 #333](https://github.com/Immutive/Immutive/issues/333) · [観測条件](contract.ja.md) · [検査結果](evidence/checks.txt)

# 在庫を読み直して注文を変更する手順を一度書く

在庫 40、他の注文 10、自分の旧引当 8。31 個に変更すると在庫不足で書き込みを止める。30 個への訂正は保存できる。読取と書込のそれぞれで資源の取得・使用・解放が中断しても、この例では同期版と非同期版の手順を一度書けば済んだ。

```csharp
var editor = new Editor();
var store = new Store();
editor.Edit(31);
var first = Workflow.Save(editor, store, default);              // InsufficientStock
editor.Edit(30);
var second = await Workflow.SaveAsync(editor, store, default);  // Saved
```

## 書くのはどの部分か

[注文の規則](Demo/Order.cs)が数量、版、編集世代、要求と応答の対応を判定する。[呼び出す手順](Demo/Workflow.cs)は次の通り。

```csharp
public static partial class Workflow
{
    [DeriveAsync]
    public static Verdict Save(Editor editor, Store store, CancellationToken token)
    {
        if (!editor.TryBegin(token, out var intent, out var stop)) return stop;
        try
        {
            Snapshot snapshot;
            using (var reader = store.OpenRead(token))
            {
                snapshot = reader.Read(token);
            }
            if (!editor.Plan(intent, snapshot, token, out var change, out stop)) return stop;
            using (var writer = store.OpenWrite(token))
            {
                if (!editor.TryDispatch(change, token, out stop)) return stop;
                var receipt = writer.Commit(change, token);
                return editor.Complete(change, receipt);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !editor.Dispatched)
        {
            return editor.Cancelled();
        }
        finally { editor.End(); }
    }
}
```

[生成器](Generator/DeriveAsync.cs)は上の同期メソッドを残し、`ValueTask<Verdict> SaveAsync(...)` を生成する。[外部処理](Demo/Store.cs)の提供者が非同期版を用意し、対応する同期メソッド 4 か所に `[Suspend]` を付ける。取得と操作をそれぞれ `await` に、二つの `using` を `await using` にする。呼び手は同期・非同期の入口を選ぶ。

資源の取得、使用、解放が 2 組で、業務コードには待機箇所が 6 つある。書き込みの中には「確定した後で応答を待つ」時間もあるため、[試験用の保存先](Demo/Delay.cs)では書込要求と応答を別々に止められる。試験で制御した境目は合計 7 か所。

## どの値をいつ守るか

1. 操作開始時に数量と編集世代を固定する。読取資源を返してから、値として残した在庫のスナップショットと画面の確認版を照合する。待機中に 30 → 12 → 30 と入力しても、編集世代で変化が分かる。
2. 書込資源を取得した後、送信の直前にも編集世代と取消を確かめる。ここまでに変更された場合は書き込まない。送信後の入力は次の下書きとして保つ。30 個の送信後に 12 個に直せば、確認済み 30、下書き 12 が残る。
3. 画面での確認と保存先での更新の間にも競合し得る。保存先は期待版の比較と更新を不可分に行う。競合後は読み直した版を利用者が明示的に受け入れ、下書きを残してやり直す。
4. 保存後に応答を失ったり待機を取り消したりしたら要照合とする。照合するまで再送せず、応答に含まれる要求と版を確かめる。送信後に実装から例外が漏れた場合も、確認できていなければ照合に進む。画面の処理中フラグは資源を返してから下ろす。

この例は一つの画面でイベントを直列処理する。保存先には別の注文による版変更を入れられる。未確認の要求は一件までで、最後の成功記録を照会でき、返却後の遅延書き込みはない。実 DB の原子性、再起動後の照合、並列な画面更新には別の保証が必要になる。

## 何が型で分かるか

[検査](Demo/Checks.cs)は 7 か所の待機の有無 128 通りと同期経路の各々について、7 か所に一つずつ取消・競合・編集・再入を挟む。3 実装で 10,836 ケース。例外、境界値、応答喪失、復旧などを含めて合計 **11,025 ケース、235,242 回の表明**。独立した期待値で返事、確認済みの値と版、下書き、保存先、外部要求の回数と順序、資源の保持と返却を照合した。全割込みの同時発生や全入力の証明は対象外。

| 意図的な誤り | 検出箇所 |
|---|---|
| 新しい失敗の分岐がない、数量を操作 ID に渡す | C# の CS8509、CS1503。警告をエラーにし、名前のない列挙値に対する CS8524 だけ局所的に抑制 |
| 一つの資源で二度送信、資源をコピー | 生成器の SYA001、SYA002 |
| 公開された非同期の相方がない | 生成器の SYA003 |
| 読取結果を次の判定に渡さない、書込結果を渡さず成功を返す | 生成器の SYA004 |
| 書込資源の取得後に編集世代を確認し忘れる | ビルドは通る。取得中の訂正で試験が検出 |
| 非同期だけが応答時の取消を無視する | ビルドは通る。確定後の取消で試験が検出 |

生成対象はグローバル名前空間の静的な部分クラスで、同じブロックに並ぶ using 文と、各資源につき直接呼ぶ一操作を扱う。引数と戻り値の型、資源の直接の使用、結果の受け渡しを調べる。任意のヘルパーの内部、意味の等価性、別名による流出全般は保証しない。生成対象外でコピーした資源の誤用は貸出世代を使って実行時に拒否した。

## 手書きとの比較

[手書き](Demo/Hand.cs)は二つの手順を個別に書いた。[共通版](Demo/Shared.cs)は通常の C# の型パラメーターとインターフェースで二つの実行関数を再利用する。生成版は実行手順を一度書いた。すべて同じ注文規則、保存先、資源、入力を用いた。共通版でもこの形に合う業務なら呼び手は手順を書き直さずに済む。生成版では具体的なメソッドのまま分岐と二つの資源の寿命を記述できる。

| 完了 | 生成 / 手書き | 同・追試 | 共通 / 手書き | 同・追試 | 各版の割当 / 回 |
|---|---:|---:|---:|---:|---:|
| sync | 0.954× | 1.005× | 0.990× | 1.001× | 0 B |
| inline | 1.037× | 0.986× | 0.994× | 0.967× | 0 B |
| read | 1.021× | 0.956× | 1.001× | 0.975× | 392 B |
| both | 0.983× | 0.972× | 1.004× | 1.016× | 392 B |
| all | 0.946× | 0.976× | 0.949× | 0.979× | 392 B |

[初回集計](evidence/summary.ja.md)・[生データ](evidence/samples.csv)・[コミットから展開した追試](evidence/repeat/summary.ja.md)・[追試データ](evidence/repeat/samples.csv)。sync は同期、inline は非同期の即時完了、read は読取操作だけ、both は読取・書込操作の両方、all は取得・解放・応答を含めた全 7 か所で止めた。手書きに対する時間比の中央値 1.10 以下、追加割当なしの目安を両測定で満たした。プロセス間でばらつきがあり、定常的な高速化は主張しない。

- [JIT 出力](evidence/jit.txt)の比較では、手書きと生成版で同期 Save が 849 バイト、非同期の入口が 184 バイト、再開処理 MoveNext が 3,945 バイト。CoreCLR の比較用逆アセンブル出力をクラス名だけ正規化すると、3 組とも一致した。アドレスを含む機械語バイト列の比較はしていない。
- all の読取・書込の合計保持時間は生成版で手書き比 0.878 倍、追試で 0.984 倍。各資源の保持時間は ArrayPool の取得直後から返却直前までを別々に測った。取得待ち時間は処理全体の計時に入る。各測定には計測自体の負担も含む。
- 手順のファイル全体は手書き 52 行 1,371 字、生成元 28 行 654 字。空行と空白文字を除き、コメント、属性、型宣言を含む。共通の注文規則は 112 行。別途、生成器 185 行と外部処理の 4 属性が必要。共通版のインターフェースと実行関数は計 79 行。手順を短縮しても基盤の維持費は残る。
- [計測](Demo/Measure.cs)は Linux x64、Xeon Platinum 8573C、SDK 10.0.405、ランタイム 10.0.16、Release、階層型コンパイル無効、CPU 2 固定。各測定 3 プロセス、各組合せ 1 万回の予熱、順番を混ぜて 9 ラウンド。29 と 30 を交互に保存する。各回 sync・inline は 8 万件、read・both は 3.2 万件、all は 2 万件。時間比は同じプロセス・ラウンド内で対にした比の中央値。
- 未完了の ValueTask を確認し、同一スレッドで順に再開する。割当はそのスレッドの GC 割当バイト。外部待ち時間とスレッド切替を切り離して実行手順を比べた。実通信、例外経路の速度、起動やビルド時間は未測定。

## 判断と追試

この形では同期と非同期を一度の記述から得られる。外部の契約と事実に応じた判断は業務と保存先で定める。[型の合う実装間で挙動の違いを検出する研究](https://github.com/Immutive/Immutive/issues/340)に引き継いだ。製品 API や配布物は変更していない。

Python 3.10 以上と上記 SDK を用意し、このディレクトリで実行する。外部パッケージは不要。検査は一時ディレクトリにコピーし、測定の出力先には新しいディレクトリを指定する。

```sh
python3 -B verify.py
python3 -B verify.py --measure --output /tmp/immutive-333-run
python3 -B summarize.py evidence/samples.csv
python3 -B jit.py
dotnet build Demo -c Release
```

Linux で CPU を固定するには 2 行目に `--cpu 2` のように使用可能な番号を指定する。4 行目は CoreCLR の JIT 出力対応環境で実行する。最終行で生成した C# は `Demo/obj/generated` にある。
