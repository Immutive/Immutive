[English](README.md) · [研究 #332](https://github.com/Immutive/Immutive/issues/332) · [観測条件](contract.ja.md) · [検査結果](evidence/checks.txt)

# 引当変更を一度書き、同期でも非同期でも保存する

この Spike では **一つの資源を借りて一度送る** 手順を C# で一度書くと、同期・非同期の両方を手書きと同じ割り当て量で実行できた。対象は在庫 40、他の注文 10、自分の注文 8 の訂正。31 は在庫不足で送らず、30 は保存できる。保存後に応答だけを失うと照合が必要になる。

```csharp
var editor = new Editor();
var store = new Store();
editor.Edit(31);
var first = Workflow.Save(editor, store, default);        // InsufficientStock
editor.Edit(30);
var second = await Workflow.SaveAsync(editor, store, default); // Saved
```

## 何を一度だけ書くか

[注文の規則](Demo/Order.cs)は入力に対して送信せずに返すか、型付きの要求を出すかを決める。戻った結果と次の画面状態も同じ場所で決める。業務側が書いた[実行手順](Demo/Workflow.cs)の全体を示す。

```csharp
public static partial class Workflow
{
    [DeriveAsync]
    public static Verdict Save(Editor editor, Store store, CancellationToken token)
    {
        var step = editor.Begin(token);
        if (!step.TrySend(out var command)) return step.Verdict;
        try
        {
            using var lease = store.Rent();
            var reply = lease.Send(command, token);
            return editor.Complete(command, reply);
        }
        finally
        {
            editor.Interrupted(command);
        }
    }
}
```

[生成器](Generator/DeriveAsync.cs)はこのメソッドを同期版として残し、`ValueTask<Verdict> SaveAsync(...)` を追加する。資源取得はどちらも同期で、非同期版では `await using var lease = store.Rent()` と `var reply = await lease.SendAsync(command, token)` を使う。呼び手は待てるかを判断して入口を選ぶ。同期的な待ち合わせやスレッドへの退避はない。

両方の入口で、[外部処理](Demo/Store.cs)が同期と非同期の実装を提供する。手順の一回記述にはこの前提がある。今回の生成対象はグローバル名前空間の静的な部分クラスに置く限定した構文。一つの using 宣言、一つの直接の Send、受け取った返事を渡す return が必要。任意の C# を変換する機能はない。

## 三つの考え方をどう取り入れたか

- [Koka の効果とハンドラー](https://github.com/koka-lang/koka/blob/d370c014eb875fa8c6aaf269a6eedf6fbb21b6d2/readme.md#L21-L33)から、要求と実行方法の分離を借りた。送る内容は `Command`、返事は `Receipt`、呼び手が次の手を選ぶための値は `Verdict`。効果は型で明示し、任意の呼び出しの効果や例外は推論しない。
- [Rust の Drop](https://github.com/rust-lang/book/blob/0dc9b6b273e51160f839868c1b8287a4e4221cec/src/ch15-03-drop.md#L1-L16)から、解放の責任を所有者のスコープに結び付けた。[取消の注意点](https://github.com/tokio-rs/website/blob/71cdb3858fbb943843e8cf0e8baf547fe22180f7/content/tokio/tutorial/select.md#L52-L68)も踏まえ、待機をやめたことと保存されなかったことを分ける。C# の構造体はコピーできる。生成対象外でも通用する借用検査器は作っていない。
- [Elm の update と Cmd](https://github.com/evancz/guide.elm-lang.org/blob/3069ee9175d86ca281a8872b6b671eb7a6b1433e/book/effects/http.md#L38-L69)から、不変な状態と要求を値として表す形を借りた。`Model.Decide` と `Model.Update` が判定し、`Editor` が画面上の現在値を更新する。送信前に処理中とし、即時の再入も抑止する。返事の到着と資源の解放の間も次の書き込みを止める。

## 何を検出できるか

[共通の検査](Demo/Checks.cs)は 3 実装 × 3 経路で計 732 回の表明を検査した。保存中に 30 から 12 に訂正すると、確認済みの 30 と下書きの 12 が残る。過去の返事を現在の要求と組み合わせる誤りにも備え、返事に要求そのものを持たせ、識別子と数量を照合する。

| 間違い・事象 | 検出と対応 |
|---|---|
| 名前付きの失敗を switch 式から消す、数量を操作 ID に渡す | C# の CS8509、CS1503。警告をエラーとし、名前のない列挙値に対する CS8524 だけを局所的に抑制 |
| 二回送る、借りた資源を別変数に移す | 生成時に SYA001、SYA002 |
| 公開された非同期の相方がない、結果を直接渡さず成功を返す | 生成時に SYA003、SYA004 |
| 非同期実装が処理せず成功と返す | コンパイルは通る。送信前失敗の例で誤答を検出 |
| 使い終わった資源のコピーを次の貸出中に使う | 所有者が貸出の世代を実行時に検査 |
| 送信前の失敗・取消、確定後の応答喪失・取消 | 前者は再試行可または取消、後者は要照合。照合まで再送しない |
| 予期しない例外 | 呼び手に伝播。確定を確認できなければ要照合。解放時だけの例外で確定を取り消さない |

失敗の受け渡しを検査しても、受け手の内部で無視した場合や呼び手が最終結果を捨てた場合は保証できない。解放は C# の using と await using に任せ、非同期解放を保留する試験でも、返却前に呼び手の処理が完了しないことを確かめた。

照合の根拠は、一つの画面と一つの保存先、直列の処理、未確認の書き込みは一件まで、資源返却後に裏で実行される書き込みがないという実験条件。保存先は直近の確認情報を保持する。プロセス再起動、複数の書き手、実 DB の耐久性には別途、操作 ID の永続化や版の照合といった保存先の保証が要る。

## 手書きとどれだけ近いか

[手書き版](Demo/Hand.cs)は同期と非同期の手順を別に書く。[共通版](Demo/Execution.cs)は通常の C# の型パラメーターとインターフェースで二つの実行関数を再利用する。生成版は上の同期手順から非同期版を得る。三者で同じ規則、同じ保存先、同じ資源、同じ入力を使う。測定対象は実行方法の差。

| 完了 | 生成 / 手書き | 同・追試 | 共通 / 手書き | 同・追試 | 各版の割当 / 回 |
|---|---:|---:|---:|---:|---:|
| sync | 0.991× | 0.996× | 1.001× | 0.991× | 0 B |
| inline | 0.998× | 0.957× | 0.998× | 0.938× | 0 B |
| paused | 0.998× | 0.991× | 1.094× | 1.032× | 224 B |

[初回集計](evidence/summary.ja.md)・[元データ](evidence/samples.csv)・[別ディレクトリへの展開後の追試](evidence/repeat/summary.ja.md)・[追試元データ](evidence/repeat/samples.csv)。両測定とも時間比の中央値 1.10 以下、割当増なしという事前の目安内。初回の共通版の中断時はプロセス別の中央値が 1.014〜1.143 倍と、判定境界をまたいだ。生成版の即時完了時の資源保持時間比も初回 1.130 倍、追試 0.882 倍と揺れた。一定の高速化や保持時間の一致は主張しない。

[比較用 JIT 出力の照合](evidence/jit.txt)では、同期の Save が 372 バイト、非同期の入口が 158 バイト、再開処理 MoveNext が 1,827 バイト。手書きと生成版で、CoreCLR の比較用逆アセンブル出力をクラス名だけ正規化すると三組とも一致した。実行時のアドレスを含む機械語バイト列の比較はしていない。

- Linux x64、Xeon Platinum 8573C、.NET SDK 10.0.405、ランタイム 10.0.16、Release、階層型コンパイル無効、CPU 2 に固定。各測定は新規 3 プロセス、各経路・実装 2 万回の予熱後に順番を混ぜて 9 ラウンド。比は同じプロセス・ラウンドでの手書き版との比の中央値。
- [計測コード](Demo/Measure.cs)では 29 と 30 の成功操作を交互に行う。sync と inline は各 16 万回、paused は 6 万回。inline は完了済みの ValueTask。paused は未完了を観測してから同一スレッドで再開する。スレッド移動もネットワーク待ちも含めない。Task は解放を遅らせる機能試験に使用。Task と ValueTask の優劣は測定していない。
- 割当は計測スレッドの GC 割当バイト。保持時間は ArrayPool でバッファーを借りた直後から返す直前まで。時間計測の費用も全版に含む。ビルド時間、初回起動、例外経路の速度、実 DB の待ち時間は対象外。

## 判断と追試

一回の送信なら共通版でも業務規則を一か所に置ける。生成版には実行手順を一度書くだけで済み、その場で検出できる誤りが増える利点がある。生成器と制限を維持する費用を考え、汎用 API の採用は未決。[複数の中断点を扱う研究](https://github.com/Immutive/Immutive/issues/333)に引き継いだ。製品と配布物は変更していない。

Python 3.10 以上と上記 SDK を用意し、このディレクトリで実行する。SDK 同梱の Roslyn を使う。検査は一時ディレクトリで実施し、測定の出力先には新しいディレクトリを指定する。

```sh
python3 -B verify.py
python3 -B verify.py --measure --output /tmp/immutive-332-run
python3 -B summarize.py evidence/samples.csv
python3 -B jit.py
```

2 行目に Linux で使用可能な CPU 番号を `--cpu 2` のように指定すると固定できる。最後の行は CoreCLR の比較用 JIT 出力が得られる環境で実行する。生成した C# は `dotnet build Demo -c Release` 後に `Demo/obj/generated` で読める。
