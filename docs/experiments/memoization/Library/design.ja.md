# 計算とキーの契約を一度決める（#566 の試作）

受注明細の金額と、テキスト中の大文字 A の出現数を同じ操作で求める。参照を共有する履歴と、再読込した同じ内容を区別する。各 memo は画面やセッションの開始時に一度だけ作る。

```csharp
using MemoStudy;

var amount = Memoization.ByIdentity<Line, long>(static x => (long)x.Price * x.Units);
var first = new Line(50, 3);
Console.WriteLine((amount.Get(first), amount.Get(first with { Units = 4 }), amount.Get(first)));
// (150, 200, 150)  元の明細の結果を再利用する。

static int CountA(string text) => text.Count(c => c == 'A');
var count = Memoization.ByIdentity<string, int>(CountA);
var text = new string('A', 5);
Console.WriteLine((count.Get(text), count.Get(text)));
// (5, 5)  同じ文字列インスタンスを再利用する。

var contents = Memoization.ByValue<string, int>(CountA, StringComparer.Ordinal, capacity: 128);
Console.WriteLine((contents.Get(text), contents.Get(new string('A', 5)), contents.Get("aaaaa")));
// (5, 5, 0)  再読込でもヒットする。OrdinalIgnoreCase を選ぶと末尾も 5 になり誤る。

sealed record Line(int Price, int Units);
```

## 記述量と保証の差

- 上の2用途で、計算の本体を除くと参照方式は各1回の生成と各観測の `Get(key)`。標準の `ConditionalWeakTable`（CWT）なら同じ各1回の表の生成と各観測の `GetValue(key, factory).Value` に加え、値型を包む型が必要。型は共用できる。関数を固定しコールバックを使い回す場合でも [Standard](../Bench/Methods.cs) は表、コールバック、取得関数の3文で足りる。1回限りの用途、非 null の参照結果、循環しないと分かる処理では差がさらに小さい。
- 同スレッド内の循環拒否まで手書きで揃えた [Hand](../Bench/Methods.cs) は、表とコールバックに加えて処理中のキーを記録し、例外時も取り除き、参照の組を検査する。試作で省けるのはこの処理の重複と、取得時に別の計算関数を渡す余地。これらは通常のジェネリクスで共有できる。型固有の生成や製品依存は要らない。
- どの方式でも不変性、関数の決定性・副作用の不在、結果を共有してよいことは呼出側の契約。ラムダの `static` も外部状態の読取りを防げない。設定変更は不変スナップショットを取り直し、別の memo を作る。取得のたびに別インスタンスが必要な結果や遅延評価の副作用がある結果は共有しない。値等価の場合、比較器が同じとする入力では表現・順序・例外を含む全観測結果が置換可能であることも必要。

## 寿命と競合

- 参照方式では CWT がキーの生存中に結果を保持する。キー自身の `Equals` は呼ばない。値型を毎回ボックス化して渡しても再利用できない。結果からキーへの逆参照だけでは両者を生かし続けないが、外部がその結果を保持したり計算関数がキーを捕捉したりすれば残る。容量や解放時期の保証はない。
- 値方式は上限を正数で明示し、登録完了順の FIFO とする。ヒットでは順序を変更しない。保持件数に対する上限であり、バイト数や処理中のキー数の上限ではない。比較器にはハッシュとの整合、安定性、スレッド安全性、例外・待機・再入がないことを求める。辞書のロック中にも呼ばれるためである。
- 両方式とも同期限定。競合時に計算が重複しても成功した登録だけを共有する。例外・取消はその呼出元に伝え、失敗を記憶しない。値方式では計算中に他スレッドが登録し、その後追い出された場合、再登録できる。関数はロックの外で実行し、他の結果の完成を待たない。
- 同じスレッドの未完了の計算と同じ memo・同じキーへの再入は `InvalidOperationException`。別キーへの再帰は可能。検査は入れ子の深さに比例し、終了後もスレッドごと・キー型ごとに作業用配列の容量が残り得る。別スレッドへ仕事を渡して待つ循環、深すぎる再帰、毎回別キーの無限再帰までは検出しない。
