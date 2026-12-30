# 公開版3種で同じ4統計を読む

[#534](https://github.com/Immutive/Immutive/issues/534) の比較用。[Peer.Create](Peer.cs) は系列ごとに独立した窓を作る。返した関数に1件渡すと、更新後の平均、標本分散（分母は件数 − 1）、最小値、最大値をこの順で返す。共通の比較範囲は窓幅2以上。各製品の公開 API で4項目が揃う組み合わせを使い、入力の除外、結果の補正、例外の捕捉は加えない。異常値への対応や1件時の分散は揃わない。

## 依存、権利、計算の違い

- `math` は [MathNet.Numerics 5.0.0](https://www.nuget.org/packages/MathNet.Numerics/5.0.0)（MIT、net6.0）。[MovingStatistics](https://github.com/mathnet/mathnet-numerics/blob/v5.0.0/src/Numerics/Statistics/MovingStatistics.cs) の `Push` と `Variance` を使う。有限値が1件なら分散は NaN。満杯後に極値を求め直すときは配列全体を走査する。NaN や無限大で内部の件数と平均をリセットし、各特殊値の影響が残る回数を管理する。リセット処理は偏差平方和をクリアしない。#507 で使った 6.0.0-beta2 と版を区別する。
- `accord` は [Accord.Statistics 3.8.0](https://www.nuget.org/packages/Accord.Statistics/3.8.0) と Accord、Accord.Math の同版（netstandard2.0）。使用する [MovingNormalStatistics](https://github.com/accord-net/framework/blob/v3.8.0/Sources/Accord.Statistics/Moving/MovingNormalStatistics.cs) と [MovingRangeStatistics](https://github.com/accord-net/framework/blob/v3.8.0/Sources/Accord.Statistics/Moving/MovingRangeStatistics.cs) のソース表示はいずれも LGPL-2.1-or-later。両者に `Push` し、3本のキューを保持する。前者は総和と二乗和の差から標本分散を求める。1件で分散は NaN。非有限値で総和などが汚染されると、窓から出ても加減算では回復できない。後者は更新ごとに窓全体を走査する。
- `quanta` は [QuanTAlib 1.0.0](https://www.nuget.org/packages/QuanTAlib/1.0.0)（Apache-2.0、net8.0）。[Sma、Variance、Min、Max](https://github.com/mihakralj/QuanTAlib/tree/a2af99711d22a2833af2eb18054f0049a3fb0224/lib) に、同じ `TValue` を新規の観測として渡す。時刻は固定、極値の減衰は0、`isPopulation: false`。4本の循環バッファを使い、[分散](https://github.com/mihakralj/QuanTAlib/blob/a2af99711d22a2833af2eb18054f0049a3fb0224/lib/statistics/Variance.cs) は1件なら0、2件以上では配列にコピーして平均と偏差平方和を再計算する。[Calc](https://github.com/mihakralj/QuanTAlib/blob/a2af99711d22a2833af2eb18054f0049a3fb0224/lib/core/abstractBase.cs) は NaN、無限大では窓を進めず直前の出力（初期値0）を返す。パッケージに依存宣言がある Microsoft.DotNet.Interactive.Formatting 1.0.0-beta.21459.1 はこの経路で使わず、書式設定や通常の NuGet 復元は検証していない。

いずれも4項目取得時の最悪更新は窓幅に比例し、保持量も窓幅に比例する。複数の型を組み合わせる場合はその費用を含める。外部のソースや DLL、パッケージをこの記録に同梱しない。各配布元の利用条件を確認し、未改変の DLL をローカルの比較にのみ使う。

## 再現

Linux、Bash、curl、unzip、GNU coreutils、.NET SDK 10.0.405 を使う。ここで実行する。

```bash
work=$(mktemp -d)
bash build.sh "$work/packages" "$work/peerbin"
```

[スクリプト](build.sh) は不足するパッケージを NuGet.org から取得し、[SHA-256](packages.sha256) を照合する。作業用の一時ディレクトリにプロジェクトを作り、対象 DLL を直接参照して net10.0 Release をビルドする。第2引数には新規の出力先を指定する。計測側はそこにある `*.dll` をすべて参照する。

[動作確認](Smoke.cs.in) は窓幅3で 1, 2, 3, 4 を投入する。最初の値では上記の分散の違いを検査し、2件目からは4項目すべてを照合する。最後の窓は平均3、標本分散1、最小2、最大4。3種とも成功を確認した。これは API の接続と基本動作の検査で、精度や性能の判定は別に行う。
