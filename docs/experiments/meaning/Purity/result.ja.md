# 100万件を集計したあと、1行を直したら何件を掛け直すか

[Pricing.cs](Pricing.cs) に書いた式は `order.Lines.Sum(x => x.Price * x.Quantity)`。入力を構造共有できる `Shared<Line>` にし、クラスに `[Derive]` を付けた。[#290 の生成器](../Inference/Generator)をリンクし、集計式を扱う処理を追加した。通常の `Pricing.Total(order)` も呼べる。

```csharp
var order = new Order(Shared<Line>.Create(1_000_000, _ => new Line(100m, 2, 0)));
var before = Pricing.Capture(order);
var edited = order with { Lines = order.Lines.SetItem(123456, new(100m, 3, 0)) };
var after = before.Update(edited);
// 200,000,000 → 200,000,100。明細比較 1、掛け算 1、小計の結合 46
```

## 何を自動化したか

- [#291](https://github.com/Immutive/Immutive/issues/291)　[検証器](Generator/Proof.cs) は Roslyn の演算ツリーから、同じコンパイル中のヘルパー、計算プロパティ、変換と型初期化まで調べる。`[Pure]` は検査を要求する印。集計のラムダは無印で検査する。検証できない場合は PURE001、純粋でも例外の可能性があるメソッドは PURE002。後者では入力順の例外を保つ必要がある。[32例](Probe/Program.cs)の内訳は全域8、例外の可能性7、拒否17。時計や可変変数だけでなく、実装を参照できない Math.Max も拒否した。[集計5例](Probe/AggregateProbe.cs)でも危険な差分コードを出さずに診断した。
- [#292](https://github.com/Immutive/Immutive/issues/292)　[生成器](Generator/Aggregate.cs) は入力行の比較式、1行の計算、集計木と通常計算の切替を生成する。[ライブラリ部分](Shared.cs) は入力木と小計の木を別に保持する。同じ枝を参照だけで飛ばし、直接の親子版では変更位置を示す印で32行のページ内を1行に絞る。版をまたぐとそのページを比較する。印は旧ページを保持しない。メモだけ変えると掛け算0回。全行を作り直すと1件しか変えなくても比較100万件。
- [#293](https://github.com/Immutive/Immutive/issues/293)　[購読例](Reactions.cs) は明示的に Publish された版で即時に差分計算し、合計の表現が変わったときだけ通知する。100円増減を一度に反映すると通知0回、別々なら2回。別途、#290 の生成した Review が上限判定を再確認する。この例は整数円で int に収まる入力、単一の書き手、同期通知を前提とする。
- [#294](https://github.com/Immutive/Immutive/issues/294)　[遅延実験](Demand.cs) は、初回集計を終えた後、同じ行を100回書き換えて最後だけ読んだ。版ごとの Lazy は最後の全件を1回計算し、即時差分と直前の Lazy を読む連鎖は各100回掛け算した。最後に**読んだ**版から直接更新すると、32行の比較と1回の掛け算で済む。100行を変えたら100回必要。途中の版の例外や通知を飛ばすため、全履歴の検証には使えない。

## 加算の順序と適用範囲

対象は位置指定の不変レコードと1クラス1本の long / decimal の Enumerable.Sum。任意の C# や LINQ 全般、純粋な関数すべてを扱う実装ではない。1行の計算が ArithmeticException を起こすと、より早い加算で別の例外が出ないか元の式を再実行する。

[long](CheckedSum.cs) は部分和の最小・最大も Int128 で保持する。[decimal](MoneySum.cs) は各項が非負で小数桁を維持できるときだけ結合する。最大の小数桁に揃えた総係数が96ビットに収まるなら、非負の部分和もすべて収まる。負数・負のゼロや丸めの疑いがあれば全件計算に戻す。数値が同じでも 1m と 1.00m は区別する。[境界試験](NumericChecks.cs) は long 117,649列と decimal 4,096列。decimal で無条件に右から括ると、例外・符号・小数桁を含め302列で差が出た。実データの発生率を表す標本ではない。

## 予備計測と追試

Linux x64、.NET 10.0.16、4論理CPU、Release、階層コンパイル無効。単価100円・数量2の100万行、7標本の中央値。入力木の作成は6.49 ms、割当28.25 MB。集計用の木を作る Capture は追加で36.78 ms、28.00 MB。割当量は保持メモリの測定値とは異なる。

| 操作 | 時間 | 割当 |
|---|---:|---:|
| 元の LINQ で合計 | 22.28 ms | 384 B |
| 1件変更した版の Update | 1.21 µs | 1,808 B |
| SetItem と Update | 1.74 µs | 3,296 B |
| メモ変更の Update | 0.67 µs | 128 B |
| 共有のない版の Update | 17.78 ms | 1,808 B |
| 負の明細を含む版の Update | 22.96 ms | 2,192 B |
| 位置と式が既知の手書き差引き | 54 ns | 0 B |

最後の手書き版はこの入力に限定した下限の参考値。例外順序や丸めを一般に保存できない。[計測コード](Bench.cs)は同じ旧版から毎回分岐する。

.NET SDK 10.0.405。このディレクトリで実行する。外部パッケージ不要。demo.html は C# で確認した12条件と8種類の変更の記録を表示する。

```sh
dotnet build -c Release -m:1 -p:UseSharedCompilation=false
DOTNET_TieredCompilation=0 dotnet bin/Release/net10.0/Purity.dll --export demo.html --bench
dotnet run -c Release --project Probe
```
