# Immutive.Axes

[English](README.md)

生成した座標も記録した座標も、補正で間隔が変わった後まで正しい位置を検索できます。

## 時刻を補正して検索する

映像のインデックス 4（0 始まり）の時刻を 1 秒から 1.125 秒に直すと、1.0625 秒以降の最初の位置が 5 から 4 に変わります。イベントの記録では、同時刻の2件を両方数えます。

```csharp
using Immutive.Axes;

var schedule = UniformAxis.Create(start: 0, step: 0.25, count: 9);
var corrected = schedule.WithValue(4, 1.125);
Console.WriteLine(schedule.LowerBound(1.0625));  // 5
Console.WriteLine(corrected.LowerBound(1.0625)); // 4

double[] times = [0, 0.75, 1.125, 1.125, 2];
var events = SampledAxis.Copy(times, allowDuplicates: true);
var match = events.Range(0.75, 1.125);
Console.WriteLine((match.Start, match.Count));    // (1, 3)
```

`WithValue` は元の列を変えず、常に `SampledAxis` を返します。補正後の列に `Step` はありません。検索では戻り値を使ってください。

## 座標を作る

- `UniformAxis.Create` は各点を `Math.FusedMultiplyAdd(step, i, start)` で定義します。負の刻みは降順です。刻み 0、負の個数、非有限値、丸め後の重複を拒否します。隣接点の差は丸めで変わります。実測値から式を推定すると、位置がずれることがあります。
- `SampledAxis.Copy` は入力をコピーし、並べ替えずに検査します。既定は重複なしの昇順です。降順の場合は `descending: true`、同値を許す場合は `allowDuplicates: true` を指定します。入力の書き換えとコピーを同時に行わないでください。
- どちらも空の列を扱えます。座標と検索値は有限の double に限り、符号付きゼロは同じ位置として比較します。補正で順序や重複の指定に反すると `ArgumentException` が発生します。順序を保つ値を指定してください。単位と対応するデータの管理は呼び出し側が行います。

## 境界を読む

共通の `OrderedAxis.LowerBound` は指定値より前の要素数を返します。昇順では指定値未満、降順では指定値より大きい要素の数です。末尾を超えると `Count` なので、添字で読む前に確認します。`Range(low, high)` は降順でも小さい方から指定します。両端を含む範囲の先頭と件数を元の並びで返します。該当なしなら件数は 0 です。

## ソースから試す

.NET 10 または 11 のプロジェクトから開発版を参照します。SDK 11 と両ランタイムで [使用例](sample/Program.cs) と [境界の検査](tests/Program.cs) を実行できます。このディレクトリで `python3 eng/ci.py` を実行します。

```sh
dotnet add reference path/to/products/Axes/src/Immutive.Axes/Immutive.Axes.csproj
```

## 費用と制限

生成列は一定のメモリを使います。丸め後の重複を式だけで除外できない場合、構築時に全点を調べます。検索は逆算した位置を実際の値で確認し、必要なら二分探索します。保存列は二分探索を使います。`Slice(start, count)` は元の生成式と位置、または元の配列全体を保持します。`ToArray()` と `WithValue` は列の長さに比例する配列を確保します。大きすぎる列では確保に失敗します。

[比較実験](https://github.com/Immutive/Immutive/blob/9712c6e6dbc1eed5a916d216dce96f38e64cb4d7e5a9cdac71944ffc3c8e1c69/docs/experiments/semantic-collections/revisit/report.ja.md)では生成列の構築と64回の検索で手書き 320 ns / 0 B、開発版と同じ型で 380 ns / 48 B でした。単一環境での参考値です。頻繁な補正や、専用処理で同じ保証を保てる用途ではコピーも含めて比較してください。
