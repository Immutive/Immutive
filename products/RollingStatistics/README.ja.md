# Immutive.RollingStatistics

[English](README.md)

倍精度の測定値には `DoubleWindow`、整数単位の計数には `Int32Window` を使います。`Push` のたびに直近の統計を値として取得でき、窓を出た値の丸め誤差は残りません。.NET 10 向けのプレビュー版で、追加パッケージは不要です。

## 導入

[GitHub Release](https://github.com/Immutive/Immutive/releases/tag/rollingstatistics/v1.0.0-alpha.1) から `Immutive.RollingStatistics.1.0.0-alpha.1.nupkg` を `./packages` に保存し、.NET 10 プロジェクトで .NET 10 SDK を使って次を実行します。

```sh
dotnet package add Immutive.RollingStatistics --version 1.0.0-alpha.1 --source ./packages
```

## 1系列を計測する

最初の例では最後に同じ測定値が2件残り、次の例では 2、3、4 が残ります。

```csharp
using Immutive.RollingStatistics;

var readings = new DoubleWindow(2);
readings.Push(0.1);
readings.Push(0.2);
var stable = readings.Push(0.2);
if (stable.Mean != 0.2 || stable.SampleVariance != 0)
    throw new InvalidOperationException();

var counts = new Int32Window(3);
counts.Push(1);
counts.Push(2);
counts.Push(3);
var latest = counts.Push(4);
if (latest != new WindowStatistics(3, 3, 1, 2, 4))
    throw new InvalidOperationException();
```

入力順が定まった系列ごとに窓を作ります。窓は可変です。共有時にはすべてのアクセスを同期してください。計測を初めからやり直すには窓を作り直します。

## 数値の契約

- `Capacity` は2以上65,536以下です。範囲外では `ArgumentOutOfRangeException` が発生します。`Count` は0から始まり、1回の更新で1件を追加し、満杯なら最古の1件を外します。取得済みの統計は変化しません。
- 平均と極値は現在の全件が対象です。標本分散の分母は `Count - 1` で、1件のときは NaN です。両版とも統計は倍精度で返します。整数版の入力は `int` です。`long` は `checked((int)sample)` で呼び出し前に範囲外を拒否します。検査なしで変換すると入力前に情報を失うことがあります。
- 有限値の和と二乗和を正確に保持し、結果を最近接丸めします。ちょうど中間なら偶数側を選びます。ごく小さい値はゼロになり、表現範囲を超えた分散は正の無限大になります。正負のゼロは同値です。ゼロの符号と NaN のペイロードは保証しません。
- NaN も1件に数え、窓にある間は4つの統計すべてが NaN になります。NaN がない場合、無限大は極値に含め、分散は NaN になります。平均は無限大と同じ符号の無限大、正負が混在すれば NaN です。窓から外れると影響が消えます。
- 環境間の比較には同じビット列の倍精度入力を使います。`decimal` との変換はランタイムの版によって差が出る場合があります。平均の計算方法を変えると、丸め境界で表示が変わる場合があります。移行前に後段の丸め、欠測値の扱い、窓が埋まる前の挙動を照合してください。

## 費用と任意の履歴保存

極値の更新では最大16件と木の1経路だけを調べます。和と二乗和からの計算量には入力型に応じた上限があり、領域は窓幅に比例します。初期化後の通常更新はマネージドヒープへの割当を必要としません。スケジューリングや GC は応答時間に影響します。平均をたまに読む用途では、毎回4統計を求める費用が上回ることがあります。

結果だけを保存する場合は `WindowStatistics` を保持します。窓を復元するには入力順も必要です。ValueCollections を使う場合は、永続化用の `ValueListBuilder<T>` に入力を循環保存し、現在位置の値を書き換えて、保存時に `ToValueList()` の結果と次の位置、件数を記録できます。`ValueList<T>.SetItem` は戻り値を保持してください。毎回の保存は処理とメモリを増やします。

## 検証

製品ディレクトリで Python 3 と `global.json` 指定の SDK を使い、パッケージ、使用例、数値をまとめて検査します。

```sh
python3 -B eng/ci.py
```

[検証範囲と実測値](https://github.com/Immutive/Immutive/issues/546) · [MIT](LICENSE)
