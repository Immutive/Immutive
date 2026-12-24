# SEM-PERF-09 P0　既存の機能と、軸の契約を持つ理由

同じ時刻に 2 点の測定値があるとき、範囲集計では両方を残し、線形補間ではどちらを採るか決まるまで入力を拒みたい。ここで必要な区別は、重複を許す整列済みの列と、隣り合う座標が必ず異なる列の違いである。

[計画](../../roadmap.md)・[#58](https://github.com/Immutive/Immutive/issues/58) に沿って、2026-12-24 時点の公開 API、実装、配布条件を調べた。対象を有限の `double` に絞り、既存の実装で足りる場面を先に切り分けた。

## どこまで既存の型で足りるか

| 用途 | 既存の選択肢 | 軸として使う際に残る責務 |
|---|---|---|
| 既知の順序で単発の検索 | [.NET の Array.BinarySearch](https://learn.microsoft.com/dotnet/api/system.array.binarysearch?view=net-10.0) は未発見時に挿入位置のビット反転を返す | 順序と比較方法を合わせる。重複時の一致位置は先頭と限らず、範囲には上下の境界探索が要る |
| 一意な要素の順序と更新 | [ImmutableSortedSet.IndexOf](https://github.com/dotnet/runtime/blob/v10.0.16/src/libraries/System.Collections.Immutable/src/System/Collections/Immutable/ImmutableSortedSet_1.cs#L568-L585) は順位または挿入位置のビット反転を返す。[ValueSortedSet](../../../products/ValueCollections/src/Immutive.ValueCollections/ValueSortedSet.cs) は集合の値等価性も提供する | 集合化すると重複が消え、元の順序違反も検出できない。ValueSortedSet では比較結果 0 と等価性の一致も必要 |
| 重複を含む列の値等価性 | [ValueArray](../../../products/ValueCollections/src/Immutive.ValueCollections/ValueArray.cs) は順序を含む等価性と定数時間の添字参照を持つ | 通常の配列入力はコピー。任意位置を更新でき、整列・有限性を保証しない。`UnsafeMoveFrom` 経由では書き換え可能な別名を残さない責任が呼び出し側にある |
| 範囲の件数、順序付き多重集合 | C5 の [SortedArray](https://github.com/sestoft/C5/blob/2422b335e68ad36b9a1ad7b48c02bab903879997/C5/Arrays/SortedArray.cs#L150-L216) は `CountTo` と半開区間の `CountFromTo` を持つ。[TreeBag](https://github.com/sestoft/C5/blob/2422b335e68ad36b9a1ad7b48c02bab903879997/C5/Trees/TreeBag.cs#L3888-L3916) は重複と読み取り専用スナップショットに対応する | SortedArray は可変で一意。外部に可変の参照を渡さず、閉区間では上端と等しい値も数える。多重集合でも各点と測定値の対応は別途必要 |
| 整列済み統計・補間 | Math.NET の [SortedArrayStatistics.Median](https://github.com/mathnet/mathnet-numerics/blob/v5.0.0/src/Numerics/Statistics/SortedArrayStatistics.cs#L85-L101) は整列済み配列を利用し、[LinearSpline.InterpolateSorted](https://github.com/mathnet/mathnet-numerics/blob/v5.0.0/src/Numerics/Interpolation/LinearSpline.cs#L62-L91) は傾きを前計算する | 補間では所有権、有限性、厳密昇順を呼び出し側で確認する。区間外も端の傾きで外挿するため、範囲外を拒否する契約には検査が要る |
| 等間隔データの生成 | [.NET の Enumerable.Sequence](https://github.com/dotnet/runtime/blob/v10.0.16/src/libraries/System.Linq/src/System/Linq/Sequence.cs#L122-L146) は刻みを足しながら列挙し、Math.NET の [Generate.LinearSpaced](https://github.com/mathnet/mathnet-numerics/blob/v5.0.0/src/Numerics/Generate.cs#L94-L111) は点数を指定し末尾を終点に揃える | 何を固定するかで丸め後の値が異なる。列挙結果や配列だけを渡すと、生成式や丸め後の厳密な順序を後続の処理が利用できない |
| ベクトル演算 | Numerics.NET は整数添字用の [Range](https://numerics.net/documentation/latest/reference/numerics.net.range) に負の刻みも指定可能。[Vector.Range](https://numerics.net/documentation/latest/reference/numerics.net.vector.range) は点数・終点の包含・[変更可否](https://numerics.net/documentation/latest/reference/numerics.net.arraymutability) を指定できる | 既定は MutableValues。Immutable 指定でも戻り値の DenseVector から生成式や厳密単調性は判別できない |

## 配布物で確認した境界

.NET 10.0.16、Release、[実験と同じ依存版](packages.lock.json) で以下を確認した。性能比較とは別の小さな再現例である。

- `double[] d = [0, 1, 1, 2]` を空の C5.SortedArray と TreeBag にそれぞれ `AddAll` した結果は 3 件と 4 件。`ImmutableSortedSet.CreateRange(d)` は 3 件、ValueArray と ValueSortedSet のコンストラクターでは 4 件と 3 件になった。一意な入力に限定した計測を重複ありの結果へ一般化できない。
- `Enumerable.Sequence(0d, 1d, 0.1d).Last()` は `0.9999999999999999`、`Generate.LinearSpaced(11, 0d, 1d)[10]` は `1`。閉区間 [1, 1] で結果に差が出る。生成法の異なる列を比べる前に、各点の一致を確認する。

Math.NET では補間器を作った後に元の配列を書き換えると、古い傾きと新しい値が同時に使われる。

```csharp
using MathNet.Numerics.Interpolation;

double[] x = [0, 1], y = [0, 2];
var spline = LinearSpline.InterpolateSorted(x, y);
Console.WriteLine(spline.Interpolate(0.5)); // 1
y[0] = 10;
Console.WriteLine(spline.Interpolate(0.5)); // 11
```

再構築した場合の期待値は 6。入力を私有コピーしてから検証すれば、作成時点での 1 を保てる。これは [入力配列の保持と係数の使い方](https://github.com/mathnet/mathnet-numerics/blob/v5.0.0/src/Numerics/Interpolation/LinearSpline.cs#L43-L134) による差で、同じ安全性を比較する場合はコピーと係数構築の両方を含める。

## PoC に残す仮説

単発の処理なら上記の検索・生成・補間を使える。複数の処理をつなぐ場合は、検証した座標を私有して切り出し後も保証を渡せば、再検査を省ける。特に等間隔の軸では、生成式と元の添字を保持して再現できれば、全座標を保存する必要がなくなる。丸めによる同値や逆算のずれ、更新による等間隔性の喪失を検査する。これらの効果を [実装](Axis.cs) と対照実験で分けて調べる。

## 比較した版と利用条件

対象フレームワークは配布物の情報。動作確認は上記の環境に限る。公開日は更新状況の目安であり、サポート期間を表さない。

- [.NET / System.Collections.Immutable 10.0.16](https://www.nuget.org/packages/System.Collections.Immutable/10.0.16) は MIT、2026-12-08 公開。net462、netstandard2.0、net8.0～10.0。実験では .NET 10 の共有フレームワークを利用。
- [Immutive.ValueCollections 1.0.2](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.0.2) は Apache-2.0、netstandard2.0、net10.0。[#17](https://github.com/Immutive/Immutive/issues/17)・[#18](https://github.com/Immutive/Immutive/issues/18) の既存契約を維持。タグと `d057fc6` のライブラリ本体の C# ソースは一致した。
- [C5 3.0.0](https://www.nuget.org/packages/C5/3.0.0) は MIT、2024-06-05 公開。netstandard2.0、net6.0、net8.0。
- [MathNet.Numerics 5.0.0](https://www.nuget.org/packages/MathNet.Numerics/5.0.0) は MIT、2022-04-03 公開。net461、net48、netstandard2.0、net5.0、net6.0。[6 系のベータ版](https://api.nuget.org/v3-flatcontainer/mathnet.numerics/index.json) は未評価。
- [Numerics.NET.Core 10.10.0](https://www.nuget.org/packages/Numerics.NET.Core/10.10.0) は商用、net462、netstandard2.0、net8.0～11.0。参照した公式 API の表示版に合わせた。[通常ライセンス第 1 条](https://www.nuget.org/packages/Numerics.NET/10.10.0/License) は開発者向けライブラリや OSS の開発・配布を対象外とするため、公開資料のみで比較し、組み込み・実測は行っていない。[10.11.0](https://www.nuget.org/packages/Numerics.NET/10.11.0) は 2026-12-19 公開、差分未確認。
