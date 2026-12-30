# ベンチマークと競合比較

[English](../en/benchmarks.md) · [計算量仕様](complexity.md) · [旧142ケースCSV](../benchmark-results-49669180104.csv)

[競合比較 CSV](../benchmark-results-e38b863-competitive.csv) · [e38b863](https://github.com/Immutive/Immutive/tree/e38b863c2ff78280edb66b90a5a55ac00eea81168f1015e89644a7e21ae07fcf/products/ValueCollections)

## 測定条件

2026-12-30、共有 Linux x64、Intel Xeon Platinum 8573C、SDK 10.0.405、.NET 10.0.16、BenchmarkDotNet 0.15.8。列には 0 から 4,095 までの整数を昇順で使いました。集合の要素と辞書のキーには、乱数のシードを 42 に固定して並べ替えた同じ 4,096 個の整数を使いました。検索は64操作を1操作に換算し、辞書と集合のヒット率は50%。一括更新は16回の編集と最終スナップショットの生成。等価比較には同じ内容の別の値を使用。競合は BCL、Badeend.ValueCollections 0.3.2、ImTools.dll 4.0.0、TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74。

別々の作業ディレクトリで辞書を CPU 1、集合を CPU 2、列を CPU 3 に固定し、並行して測定しました。CPU 0 と 4 でも別の処理が動きました。各ケースは起動1回、準備3回、計測3回です。CSV には表の114件と、実装や出力の条件が異なる11件を収録しました。125件のうち100件で99.9%信頼区間の半幅が平均を超えました。共有環境での少数の試行から速度の順位は判断できません。

下表で比較する製品の集合は `ValueSet` と `ValueHashSet` です。ソート済み集合の `SetEquals` や `Add` の効果はこの表からは判断できません。[集合操作の計算量](complexity.md#set) ・ [前回の比較](../benchmark-results-27fd8eb-competitive.csv) ・ [前回の保持量](../benchmark-retained-27fd8eb.json)

辞書と集合の測定、動作確認の初回は BenchmarkDotNet が生成したプロジェクトのビルドが120秒で時間切れになりました。ビルドの上限だけを600秒に延ばし、計測条件は維持しました。再現するには、同じコミットの作業ディレクトリを3つ用意し、各製品ディレクトリで対応するブロックを並行して実行します。

```sh
export DOTNET_PROCESSOR_COUNT=1 NuGetAudit=false UseSharedCompilation=false
taskset -c 1 dotnet build benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release
taskset -c 1 dotnet benchmarks/Immutive.ValueCollections.BenchmarkDotNet/bin/Release/net10.0/Immutive.ValueCollections.BenchmarkDotNet.dll --filter '*CompetitiveDictionaryBenchmarks*' '*CompetitiveDictionaryEqualityBenchmarks*' --artifacts "$PWD/artifacts/benchmarks/measurement/competitive-dictionary" --exporters json --job short --buildTimeout 600
```

```sh
export DOTNET_PROCESSOR_COUNT=1 NuGetAudit=false UseSharedCompilation=false
taskset -c 2 python3 -B benchmarks/run.py retained --profile competitive-dictionary
taskset -c 2 dotnet build benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release
taskset -c 2 dotnet benchmarks/Immutive.ValueCollections.BenchmarkDotNet/bin/Release/net10.0/Immutive.ValueCollections.BenchmarkDotNet.dll --filter '*CompetitiveSetBenchmarks*' --artifacts "$PWD/artifacts/benchmarks/measurement/competitive-set" --exporters json --job short --buildTimeout 600
```

```sh
export DOTNET_PROCESSOR_COUNT=1 NuGetAudit=false UseSharedCompilation=false
taskset -c 3 python3 -B benchmarks/run.py smoke
taskset -c 3 dotnet build benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release
taskset -c 3 dotnet benchmarks/Immutive.ValueCollections.BenchmarkDotNet/bin/Release/net10.0/Immutive.ValueCollections.BenchmarkDotNet.dll --filter '*CompetitiveSequenceBenchmarks*' --artifacts "$PWD/artifacts/benchmarks/measurement/competitive-sequence" --exporters json --job short --buildTimeout 600
```

動作確認は時間の集計に含めません。動作確認の Dry ビルドで時間切れになった場合は、同じ製品ディレクトリで次の手順だけを再実行します。今回の再試行には CPU 4 を使いました。

```sh
taskset -c 4 dotnet benchmarks/Immutive.ValueCollections.BenchmarkDotNet/bin/Release/net10.0/Immutive.ValueCollections.BenchmarkDotNet.dll --filter '*PipelineSmokeBenchmarks*' --job Dry --artifacts "$PWD/artifacts/benchmarks/dry" --exporters json --buildTimeout 600
```

## 利用上の判断

頻繁な更新と多世代保持には永続型、読み取り中心にはHash/Frozen、連続データにはArrayを候補とする。配列の等価比較および競合比較の測定結果は、それぞれのワークロードで評価する。競合が速い操作もあり、全面的な優位性は主張しない。BuilderのBuildは再編集可能だが競合の終端Buildとは契約が異なる。Moveは排他的所有権が必要（外部UnsafeMoveFrom）。

## 操作別の競合比較（114ケース）

各操作でValueCollectionsの2種類の内部表現をそれぞれ1.00とする。比率は「対象÷基準」で、小さいほど低コスト。各比率欄は実行時間比 / 割当比。基準割当が0なら — とし、実測B/opで比較する。時間の単位はns/op、Errorは99.9%信頼区間の半幅。太字は基準実装。異なる操作やCPUの倍率は比較しない。

辞書のバッチはBadeendの再利用可能な出力を比較する。シーケンス・集合のバッチはBadeendの終端出力を使用するため、Builderのライフサイクルは同一ではない。

<!-- competitive:start -->

### シーケンス

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 64187.77 | 1022480.12 | 16440 | 2.84 / 0.50 | 6.78 / 13.01 |
| BCL ImmutableList | 12327.90 | 49128.03 | 1176 | 0.55 / 0.04 | 1.30 / 0.93 |
| **ValueArray** | 22567.46 | 209193.57 | 32928 | 1.00 / 1.00 | 2.38 / 26.05 |
| **ValueList** | 9470.16 | 46260.09 | 1264 | 0.42 / 0.04 | 1.00 / 1.00 |
| Badeend | 15076.96 | 68584.02 | 16456 | 0.67 / 0.50 | 1.59 / 13.02 |
| Trees | 38819.97 | 80281.70 | 560 | 1.72 / 0.02 | 4.10 / 0.44 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 10593.39 | 46000.61 | 16408 | 0.80 / 1.00 | 0.03 / 0.08 |
| BCL ImmutableList | 370525.03 | 1242021.60 | 196632 | 27.94 / 11.95 | 1.19 / 1.00 |
| **ValueArray** | 13262.65 | 105244.68 | 16448 | 1.00 / 1.00 | 0.04 / 0.08 |
| **ValueList** | 310277.75 | 1533952.34 | 196672 | 23.39 / 11.96 | 1.00 / 1.00 |
| Badeend | 8672.23 | 39702.01 | 16456 | 0.65 / 1.00 | 0.03 / 0.08 |
| Trees | 489208.23 | 705733.00 | 45776 | 36.89 / 2.78 | 1.58 / 0.23 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 6468.66 | 12454.66 | 0 | 0.29 / — | 0.09 / — |
| BCL ImmutableList | 134374.22 | 202959.44 | 0 | 6.01 / — | 1.87 / — |
| **ValueArray** | 22376.98 | 32656.40 | 0 | 1.00 / — | 0.31 / — |
| **ValueList** | 72000.10 | 25845.93 | 0 | 3.22 / — | 1.00 / — |
| Badeend | 5334.18 | 5847.67 | 0 | 0.24 / — | 0.07 / — |
| Trees | 135936.50 | 225650.84 | 0 | 6.07 / — | 1.89 / — |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 521.79 | 578.62 | 0 | 1.00 / — | <0.01 / — |
| BCL ImmutableList | 1073851.68 | 5578213.14 | 0 | 2065.13 / — | 4.88 / — |
| **ValueArray** | 519.99 | 227.24 | 0 | 1.00 / — | <0.01 / — |
| **ValueList** | 220072.20 | 159269.02 | 0 | 423.22 / — | 1.00 / — |
| Badeend | 508.64 | 165.79 | 0 | 0.98 / — | <0.01 / — |
| Trees | 1546341.50 | 770455.65 | 0 | 2973.78 / — | 7.03 / — |

**インデックス参照（1回当たり）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 0.87 | 0.65 | 0 | 0.69 / — | 0.02 / — |
| BCL ImmutableList | 25.29 | 5.75 | 0 | 20.06 / — | 0.54 / — |
| **ValueArray** | 1.26 | 6.36 | 0 | 1.00 / — | 0.03 / — |
| **ValueList** | 46.72 | 17.28 | 0 | 37.07 / — | 1.00 / — |
| Badeend | 13.56 | 89.27 | 0 | 10.76 / — | 0.29 / — |
| Trees | 159.75 | 278.78 | 0 | 126.73 / — | 3.42 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 7507.39 | 44793.69 | 16408 | 1.44 / 1.00 | 60.80 / 146.50 |
| BCL ImmutableList | 93.48 | 348.85 | 72 | 0.02 / <0.01 | 0.76 / 0.64 |
| **ValueArray** | 5216.64 | 17328.20 | 16448 | 1.00 / 1.00 | 42.25 / 146.86 |
| **ValueList** | 123.47 | 100.14 | 112 | 0.02 / 0.01 | 1.00 / 1.00 |
| Badeend | 5604.67 | 19871.46 | 16456 | 1.07 / 1.00 | 45.39 / 146.93 |
| Trees | 1399.74 | 4464.92 | 464 | 0.27 / 0.03 | 11.34 / 4.14 |

### 集合

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 61167.38 | 358979.02 | 5704 | 1.80 / 0.99 | 0.43 / 0.04 |
| BCL FrozenSet | 629858.58 | 1498516.77 | 175304 | 18.51 / 30.31 | 4.47 / 1.12 |
| **ValueSet** | 34028.47 | 449906.30 | 5784 | 1.00 / 1.00 | 0.24 / 0.04 |
| **ValueHashSet** | 140801.94 | 3468342.73 | 155880 | 4.14 / 26.95 | 1.00 / 1.00 |
| Badeend | 340327.03 | 1531232.19 | 77896 | 10.00 / 13.47 | 2.42 / 0.50 |
| Trees | 397104.61 | 242949.11 | 4808 | 11.67 / 0.83 | 2.82 / 0.03 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 5487373.81 | 20477342.92 | 229456 | 0.98 / 1.00 | 43.21 / 2.94 |
| BCL FrozenSet | 581155.94 | 822441.58 | 175241 | 0.10 / 0.76 | 4.58 / 2.25 |
| **ValueSet** | 5606637.01 | 4125330.26 | 229488 | 1.00 / 1.00 | 44.15 / 2.94 |
| **ValueHashSet** | 127000.78 | 70754.38 | 77936 | 0.02 / 0.34 | 1.00 / 1.00 |
| Badeend | 231869.26 | 913283.21 | 77896 | 0.04 / 0.34 | 1.83 / 1.00 |
| Trees | 23137419.10 | 77570850.60 | 344240 | 4.13 / 1.50 | 182.18 / 4.42 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 1370588.35 | 1829605.58 | 0 | 1.03 / — | 29.09 / — |
| BCL FrozenSet | 8765.40 | 51842.97 | 0 | 0.01 / — | 0.19 / — |
| **ValueSet** | 1331912.31 | 2951304.63 | 0 | 1.00 / — | 28.27 / — |
| **ValueHashSet** | 47120.30 | 224232.39 | 0 | 0.04 / — | 1.00 / — |
| Badeend | 18570.34 | 30804.82 | 0 | 0.01 / — | 0.39 / — |
| Trees | 426694.53 | 733415.14 | 0 | 0.32 / — | 9.06 / — |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 6310879.78 | 23871479.47 | 78040 | 2.39 / — | 73.87 / — |
| BCL FrozenSet | 227848.88 | 881064.03 | 0 | 0.09 / — | 2.67 / — |
| **ValueSet** | 2637703.99 | 2847870.37 | 0 | 1.00 / — | 30.88 / — |
| **ValueHashSet** | 85429.38 | 11418.15 | 0 | 0.03 / — | 1.00 / — |
| Badeend | 64772.72 | 106987.40 | 0 | 0.02 / — | 0.76 / — |
| Trees | 11329637.16 | 12443569.69 | 131752 | 4.30 / — | 132.62 / — |

**集合検索（成功率50%）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 122.57 | 721.13 | 0 | 1.18 / — | 5.72 / — |
| BCL FrozenSet | 14.96 | 57.22 | 0 | 0.14 / — | 0.70 / — |
| **ValueSet** | 103.86 | 166.99 | 0 | 1.00 / — | 4.85 / — |
| **ValueHashSet** | 21.43 | 49.14 | 0 | 0.21 / — | 1.00 / — |
| Badeend | 164.89 | 239.01 | 0 | 1.59 / — | 7.69 / — |
| Trees | 2052.72 | 8053.32 | 136 | 19.76 / — | 95.79 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 1819.46 | 4650.04 | 832 | 0.99 / 0.96 | 0.05 / 0.01 |
| BCL FrozenSet | 1389972.41 | 18946411.44 | 175248 | 759.90 / 202.83 | 36.23 / 2.25 |
| **ValueSet** | 1829.15 | 5869.40 | 864 | 1.00 / 1.00 | 0.05 / 0.01 |
| **ValueHashSet** | 38368.94 | 249503.52 | 77936 | 20.98 / 90.20 | 1.00 / 1.00 |
| Badeend | 115503.18 | 476513.87 | 77896 | 63.15 / 90.16 | 3.01 / 1.00 |
| Trees | 4499.34 | 1266.74 | 824 | 2.46 / 0.95 | 0.12 / 0.01 |

### 辞書

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 18196.85 | 139120.96 | 3176 | 0.41 / 0.96 | 0.08 / 0.02 |
| BCL FrozenDictionary | 1399307.58 | 5865331.79 | 243904 | 31.44 / 73.47 | 5.91 / 1.25 |
| **ValueDictionary** | 44512.28 | 115739.01 | 3320 | 1.00 / 1.00 | 0.19 / 0.02 |
| **ValueHashDictionary** | 236676.38 | 759192.55 | 194833 | 5.32 / 58.68 | 1.00 / 1.00 |
| Badeend (reusable) | 473809.97 | 721719.20 | 194672 | 10.64 / 58.64 | 2.00 / 1.00 |
| ImTools | 12471.43 | 16710.40 | 5080 | 0.28 / 1.53 | 0.05 / 0.03 |
| Trees | 495461.68 | 2406172.41 | 11584 | 11.13 / 3.49 | 2.09 / 0.06 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 6429008.89 | 8200354.11 | 229448 | 0.89 / 1.00 | 20.64 / 2.35 |
| BCL FrozenDictionary | 2057739.71 | 10776169.20 | 469215 | 0.29 / 2.04 | 6.61 / 4.82 |
| **ValueDictionary** | 7196129.90 | 13791462.28 | 229480 | 1.00 / 1.00 | 23.10 / 2.36 |
| **ValueHashDictionary** | 311513.83 | 635047.82 | 97432 | 0.04 / 0.42 | 1.00 / 1.00 |
| Badeend | 131062.56 | 856846.94 | 97336 | 0.02 / 0.42 | 0.42 / 1.00 |
| ImTools | 7936925.59 | 25237910.87 | 1359120 | 1.10 / 5.92 | 25.48 / 13.95 |
| Trees | 21297403.47 | 38461746.22 | 390264 | 2.96 / 1.70 | 68.37 / 4.01 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1485034.18 | 8271100.80 | 0 | 1.44 / — | 58.75 / — |
| BCL FrozenDictionary | 18022.11 | 18697.55 | 0 | 0.02 / — | 0.71 / — |
| **ValueDictionary** | 1028247.12 | 9669853.20 | 0 | 1.00 / — | 40.68 / — |
| **ValueHashDictionary** | 25275.51 | 30781.69 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 25668.27 | 20591.03 | 0 | 0.02 / — | 1.02 / — |
| ImTools | 908818.64 | 8807300.96 | 176 | 0.88 / — | 35.96 / — |
| Trees | 433260.88 | 490922.15 | 0 | 0.42 / — | 17.14 / — |

**キー検索（成功率50%）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 109.69 | 147.54 | 0 | 1.48 / — | 7.13 / — |
| BCL FrozenDictionary | 120.07 | 2092.85 | 0 | 1.62 / — | 7.80 / — |
| **ValueDictionary** | 74.27 | 341.98 | 0 | 1.00 / — | 4.82 / — |
| **ValueHashDictionary** | 15.39 | 23.74 | 0 | 0.21 / — | 1.00 / — |
| Badeend | 14.21 | 15.16 | 0 | 0.19 / — | 0.92 / — |
| ImTools | 133.42 | 642.38 | 0 | 1.80 / — | 8.67 / — |
| Trees | 1641.33 | 981.07 | 136 | 22.10 / — | 106.63 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 3726.45 | 6414.68 | 432 | 4.63 / 0.93 | 0.03 / <0.01 |
| BCL FrozenDictionary | 1505152.30 | 5023666.20 | 243904 | 1870.26 / 525.66 | 13.68 / 2.50 |
| **ValueDictionary** | 804.78 | 680.26 | 464 | 1.00 / 1.00 | 0.01 / <0.01 |
| **ValueHashDictionary** | 110042.23 | 576669.36 | 97400 | 136.74 / 209.91 | 1.00 / 1.00 |
| Badeend | 150261.13 | 737137.12 | 97336 | 186.71 / 209.78 | 1.37 / 1.00 |
| ImTools | 235.31 | 240.88 | 200 | 0.29 / 0.43 | <0.01 / <0.01 |
| Trees | 9626.42 | 9004.39 | 1824 | 11.96 / 3.93 | 0.09 / 0.02 |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 5161126.38 | 16011032.57 | 0 | 2.39 / — | 95.01 / — |
| BCL FrozenDictionary | 51201.12 | 35320.68 | 0 | 0.02 / — | 0.94 / — |
| **ValueDictionary** | 2161633.44 | 2862392.07 | 0 | 1.00 / — | 39.79 / — |
| **ValueHashDictionary** | 54320.98 | 6348.96 | 0 | 0.03 / — | 1.00 / — |
| Badeend | 48653.09 | 31884.56 | 0 | 0.02 / — | 0.90 / — |
| ImTools | 1345822.19 | 3629842.09 | 176 | 0.62 / — | 24.78 / — |
| Trees | 7572607.94 | 4868104.11 | 557056 | 3.50 / — | 139.40 / — |


<!-- competitive:end -->

## 保持メモリ

辞書4,096件を64回更新し、最新版だけを保持した場合と全65版を保持した場合を比較しました。表は強制 GC を使って測ったマネージドヒープの差分5回の中央値です。ピーク使用量や累積割当は含みません。

| Implementation | Latest only (B) | All 65 (B) |
|---|---:|---:|
| BCL Immutable | 229448 | 257736 |
| BCL Frozen | 113752 | 7392344 |
| ValueDictionary | 229480 | 259792 |
| ValueHashDictionary | 97432 | 6328376 |
| Badeend | 97368 | 6324240 |
| ImTools | 197680 | 233952 |
| Trees | 128568 | 190608 |

[辞書の保持量の全試行](../benchmark-retained-e38b863.json)

## 過去の測定（2026-12-17）

以下は旧版の測定記録です。今回の候補で再測定した範囲は上記の比較と辞書の保持量です。 [CSV](../benchmark-results-50022650896-competitive.csv) · [CI](https://github.com/Immutive/ValueCollections/actions/runs/50022650896) · [当時の入力と測定条件](https://github.com/Immutive/Immutive/blob/bf5b819b26eab92ff19ff07c4c7292fe88e8c0a49b09df7ff73151f944d26e41/products/ValueCollections/docs/ja/benchmarks.md)


### 所有権移管

source構築込みの測定。移管のみの割当はN32/N4096でArray 40 B、HashSet 104 B、Dictionary 128 B。source構築時間は残る。

| Type | Copy mean ± Error (µs) | Move mean ± Error (µs) | Copy (allocated) | Move (allocated) |
|---|---:|---:|---:|---:|
| Array | 1.692 ± 1.701 | 0.794 ± 0.936 | 32.09 KiB | 16.06 KiB |
| HashSet | 29.125 ± 17.843 | 25.424 ± 2.804 | 152.18 KiB | 76.17 KiB |
| Dictionary | 58.984 ± 8.757 | 23.225 ± 6.975 | 190.23 KiB | 95.20 KiB |

### Orderedスナップショット（同一run）

| Implementation | Latest only (B) | All 65 (B) |
|---|---:|---:|
| BCL OrderedDictionary | 97376 | 6324760 |
| ValueOrderedDictionary | 130296 | 8463024 |
| ValueSortedArrayDictionary | 32960 | 2140864 |

[保持メモリの測定データ](../benchmark-retained-50022650896.json)。

### 重点測定（旧版）

Frozenは旧経路の再現、SortedArray/Orderedはコンストラクター再構築との比較であり、旧バイナリとの比較ではない。

| Operation | Reference mean ± Error (µs) | Optimized mean ± Error (µs) | Reference / optimized allocation |
|---|---:|---:|---|
| Hash dictionary interface / native equality | 20.513 ± 1.989 | 18.194 ± 2.779 | 0 / 0 B |
| Frozen dictionary replacement | 393.791 ± 311.084 | 88.197 ± 16.191 | 986892 / 243912 B |
| Sorted array dictionary Build | 206.100 ± 6.887 | 84.302 ± 15.499 | 452978 / 110760 B |
| Ordered dictionary Build | 37.492 ± 2.362 | 11.917 ± 1.652 | 130264 / 130264 B |

Orderedの直接構築は34.978 µs、BCLは17.965 µs（Errorは5.767、1.566 µs）。配列等価比較は32/4096件、既定/modulo-17 comparer、等しい入力/末尾のみ異なる入力を比較。ValueArray/BCLの平均比は1.00〜1.41、全条件で割当0 B。[配列測定](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857442)。

### Builderの契約をそろえた比較

4096件の辞書、16件の既存値変更、Builder生成から最終snapshotまで。ShortRun、同一run内の平均。時間比・割当比は各契約のValueHashDictionaryを1とする。

| 実装・操作 | µs | Error (µs) | B/op | 時間比 | 割当比 |
|---|---:|---:|---:|---:|---:|
| ValueHashDictionary MoveToImmutable | 20.241 | 39.169 | 97562 | 1.00 | 1.00 |
| Badeend Build | 24.620 | 6.415 | 97336 | 1.22 | 1.00 |
| ValueHashDictionary Build | 61.664 | 10.554 | 194837 | 1.00 | 1.00 |
| Badeend ToValueDictionary | 39.469 | 3.419 | 194672 | 0.64 | 1.00 |

永続ValueDictionaryのBuildは2.023 µs（3320 B/op）、MoveToImmutableは2.034 µs（3320 B/op）。平均値の順位は測定誤差を考慮する必要がある。MoveToImmutableはBuilderを空にする一方、Badeend Buildは編集を終了する。 [測定ログ](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857631)

### OrderedとSortedの等価比較

独立した等しい4096件の整数コレクション、同一の順序・等価比較方針。同一runnerのShortRun。Sharedは公開ValueEqualityの検索・列挙経路、Nativeは位置またはソート順の直接比較です。順序Comparerのインスタンスやストレージが異なる場合は共通経路を使用します。

| 型 | Shared 平均 ± Error (µs) | Native 平均 ± Error (µs) | Shared / Native 割当 |
|---|---:|---:|---:|
| Ordered dictionary | 11.878 ± 0.091 | 6.864 ± 0.260 | 0 / 0 B |
| Sorted array dictionary | 180.618 ± 0.940 | 18.114 ± 0.362 | 0 / 0 B |
| Sorted set | 190.686 ± 27.524 | 77.773 ± 1.869 | 64 / 0 B |
| Sorted tree dictionary | 345.306 ± 2.972 | 56.964 ± 3.232 | 56 / 0 B |

ErrorはBenchmarkDotNetの報告する区間の半幅であり、標準偏差ではありません。測定値は正確な高速化率を保証しません。[測定ログ](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857531)。過去のOrdered同一run比較は20.244対9.810 µs、両方割当0 Bでした（[ログ](https://github.com/Immutive/ValueCollections/actions/runs/49792986740/job/153405222989)）。

### Frozen等価比較・旧版

| Type | Shared (µs) | Native (µs) | Shared / Native time | Shared / Native allocation |
|---|---:|---:|---:|---:|
| FrozenSet | 9.453 | 7.079 | 1.34 | 32 / 0 B |
| FrozenDictionary | 24.020 | 18.243 | 1.32 | 40 / 0 B |

[Set](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857539) · [Dictionary](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857631)

### レコードのスナップショット

大文字・小文字を区別しない文字列キーとレコードを用い、サイズと編集件数を変える。文字列ハッシュのランダム化によってプロセス間で永続ツリーの形状や割当数が変化し得る。操作ごとに最終スナップショットを構築する。同一サイズ・編集件数内で比較する。保持メモリは事前生成したキー、レコードを除く。

| Size | Updates | Method | Mean (µs) | Error (µs) | B/op |
| ---: | ---: | --- | ---: | ---: | ---: |
| 128 | 1 | BclPersistent | 0.167 | 0.013 | 360 |
| 128 | 1 | ValuePersistent | 0.160 | 0.007 | 328 |
| 128 | 1 | ValueHash | 1.112 | 0.028 | 3848 |
| 128 | 1 | PersistentBuilder | 0.138 | 0.015 | 312 |
| 128 | 1 | HashBuilder | 2.199 | 0.167 | 7728 |
| 128 | 16 | BclPersistent | 2.772 | 0.122 | 5504 |
| 128 | 16 | ValuePersistent | 2.625 | 0.006 | 5504 |
| 128 | 16 | ValueHash | 17.306 | 5.727 | 61568 |
| 128 | 16 | PersistentBuilder | 1.798 | 0.152 | 2360 |
| 128 | 16 | HashBuilder | 2.509 | 0.245 | 7728 |
| 4096 | 1 | BclPersistent | 0.145 | 0.009 | 296 |
| 4096 | 1 | ValuePersistent | 0.079 | 0.002 | 136 |
| 4096 | 1 | ValueHash | 65.050 | 0.875 | 136300 |
| 4096 | 1 | PersistentBuilder | 0.203 | 0.016 | 504 |
| 4096 | 1 | HashBuilder | 121.904 | 4.847 | 272664 |
| 4096 | 16 | BclPersistent | 3.410 | 0.139 | 7040 |
| 4096 | 16 | ValuePersistent | 3.807 | 0.211 | 8576 |
| 4096 | 16 | ValueHash | 867.914 | 13.126 | 2180807 |
| 4096 | 16 | PersistentBuilder | 2.359 | 0.294 | 3832 |
| 4096 | 16 | HashBuilder | 108.565 | 4.102 | 272664 |

| Storage | Latest only (B) | All 65 (B) |
| --- | ---: | ---: |
| persistent | 262280 | 296400 |
| hash | 136320 | 8858352 |

[レコード更新プロファイル](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857370)

### 再現と出典

測定対象のコミットをcheckoutし、benchmark guideのprofileとフィルターを使用する。現在のコードを測る場合は別の測定として記録する。共有runnerの測定値は性能保証ではない。

- [142-case measurement](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7753030395)
- [#34](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7763990655), [#35](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764321462), [#36](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764530292), [#37](https://github.com/Immutive/ValueCollections/issues/37), [#38](https://github.com/Immutive/ValueCollections/issues/38)
- [Benchmark guide](https://github.com/Immutive/ValueCollections/blob/main/benchmarks/README.md)
