# ベンチマークと競合比較

[English](../en/benchmarks.md) · [計算量仕様](complexity.md) · [旧142ケースCSV](../benchmark-results-49669180104.csv)

[競合比較 CSV](../benchmark-results-9ba7f3d-competitive.csv) · [9ba7f3d](https://github.com/Immutive/Immutive/tree/9ba7f3d952708b9d5ef29b59d0f19b2e0c55fee7cae5571c2bb0e2b8eab97987/products/ValueCollections)

## 測定条件

2026-12-30～2026-12-31、共有 Linux x64、Intel Xeon Platinum 8573C、SDK 10.0.405、.NET 10.0.16、BenchmarkDotNet 0.15.8。列には 0 から 4,095 までの整数を昇順で使いました。集合の要素と辞書のキーには、乱数のシードを 42 に固定して並べ替えた同じ 4,096 個の整数を使いました。検索は64操作を1操作に換算し、辞書と集合のヒット率は50%。一括更新は16回の編集と最終スナップショットの生成。等価比較には同じ内容の別の値を使用。競合は BCL、Badeend.ValueCollections 0.3.2、ImTools.dll 4.0.0、TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74。

別々の作業ディレクトリで辞書を CPU 1、集合を CPU 2、列を CPU 3 に固定して測定しました。各ケースは起動1回、準備3回、計測3回です。CSV には表の114件と、実装や出力の条件が異なる11件を収録しました。125件のうち91件で99.9%信頼区間の半幅が平均を超えました。共有環境での少数の試行から速度の順位は判断できません。

この比較はソート済み辞書やソート済み集合、独自の比較器を使う場合の費用を示しません。[計算量とメモリ](complexity.md) ・ [前回の比較](../benchmark-results-e38b863-competitive.csv) ・ [前回の保持量](../benchmark-retained-e38b863.json)

同じコミットの作業ディレクトリを3つ用意し、各製品ディレクトリで対応するブロックを並行して実行します。BenchmarkDotNet が生成するプロジェクトにはビルドの上限を600秒に設定しました。動作確認の Dry の結果は比較表に含めていません。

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
taskset -c 3 dotnet build benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release
taskset -c 3 dotnet run --project benchmarks/Immutive.ValueCollections.Benchmarks -c Release -- --smoke
taskset -c 3 dotnet benchmarks/Immutive.ValueCollections.BenchmarkDotNet/bin/Release/net10.0/Immutive.ValueCollections.BenchmarkDotNet.dll --competition-smoke
taskset -c 3 dotnet benchmarks/Immutive.ValueCollections.BenchmarkDotNet/bin/Release/net10.0/Immutive.ValueCollections.BenchmarkDotNet.dll --list flat
taskset -c 3 dotnet benchmarks/Immutive.ValueCollections.BenchmarkDotNet/bin/Release/net10.0/Immutive.ValueCollections.BenchmarkDotNet.dll --filter '*PipelineSmokeBenchmarks*' --job Dry --artifacts "$PWD/artifacts/benchmarks/dry" --exporters json --buildTimeout 600
taskset -c 3 dotnet benchmarks/Immutive.ValueCollections.BenchmarkDotNet/bin/Release/net10.0/Immutive.ValueCollections.BenchmarkDotNet.dll --filter '*CompetitiveSequenceBenchmarks*' --artifacts "$PWD/artifacts/benchmarks/measurement/competitive-sequence" --exporters json --job short --buildTimeout 600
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
| BCL ImmutableArray | 11872.37 | 90062.85 | 16440 | 1.00 / 0.50 | 3.46 / 13.01 |
| BCL ImmutableList | 4580.61 | 42732.64 | 1176 | 0.39 / 0.04 | 1.33 / 0.93 |
| **ValueArray** | 11863.31 | 37984.50 | 32888 | 1.00 / 1.00 | 3.46 / 26.02 |
| **ValueList** | 3432.05 | 1427.33 | 1264 | 0.29 / 0.04 | 1.00 / 1.00 |
| Badeend | 6511.76 | 13479.28 | 16456 | 0.55 / 0.50 | 1.90 / 13.02 |
| Trees | 24685.45 | 23032.92 | 560 | 2.08 / 0.02 | 7.19 / 0.44 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 6171.15 | 17227.64 | 16408 | 0.96 / 1.00 | 0.03 / 0.08 |
| BCL ImmutableList | 415252.16 | 637977.56 | 196632 | 64.78 / 11.95 | 2.16 / 1.00 |
| **ValueArray** | 6410.42 | 11078.56 | 16448 | 1.00 / 1.00 | 0.03 / 0.08 |
| **ValueList** | 192419.54 | 53924.12 | 196672 | 30.02 / 11.96 | 1.00 / 1.00 |
| Badeend | 6447.48 | 15152.60 | 16456 | 1.01 / 1.00 | 0.03 / 0.08 |
| Trees | 310472.76 | 397493.70 | 45776 | 48.43 / 2.78 | 1.61 / 0.23 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 3482.85 | 1235.55 | 0 | 0.96 / — | 0.05 / — |
| BCL ImmutableList | 117730.12 | 210326.21 | 0 | 32.55 / — | 1.82 / — |
| **ValueArray** | 3617.37 | 2474.88 | 0 | 1.00 / — | 0.06 / — |
| **ValueList** | 64586.17 | 109417.41 | 0 | 17.85 / — | 1.00 / — |
| Badeend | 4216.98 | 4288.71 | 0 | 1.17 / — | 0.07 / — |
| Trees | 101099.26 | 72399.10 | 0 | 27.95 / — | 1.57 / — |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 418.22 | 153.83 | 0 | 1.00 / — | <0.01 / — |
| BCL ImmutableList | 858845.25 | 1616247.07 | 0 | 2060.17 / — | 4.16 / — |
| **ValueArray** | 416.88 | 192.69 | 0 | 1.00 / — | <0.01 / — |
| **ValueList** | 206606.52 | 182523.17 | 0 | 495.60 / — | 1.00 / — |
| Badeend | 1551.94 | 5988.73 | 0 | 3.72 / — | 0.01 / — |
| Trees | 1314307.62 | 349858.13 | 0 | 3152.71 / — | 6.36 / — |

**インデックス参照（1回当たり）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 0.74 | 0.27 | 0 | 0.82 / — | 0.03 / — |
| BCL ImmutableList | 21.98 | 36.64 | 0 | 24.53 / — | 0.98 / — |
| **ValueArray** | 0.90 | 0.48 | 0 | 1.00 / — | 0.04 / — |
| **ValueList** | 22.37 | 29.38 | 0 | 24.96 / — | 1.00 / — |
| Badeend | 1.31 | 1.32 | 0 | 1.46 / — | 0.06 / — |
| Trees | 138.59 | 359.60 | 0 | 154.64 / — | 6.20 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 6876.33 | 23358.82 | 16408 | 1.40 / 1.00 | 98.48 / 146.50 |
| BCL ImmutableList | 58.11 | 190.33 | 72 | 0.01 / <0.01 | 0.83 / 0.64 |
| **ValueArray** | 4901.63 | 5821.88 | 16448 | 1.00 / 1.00 | 70.20 / 146.86 |
| **ValueList** | 69.83 | 34.92 | 112 | 0.01 / 0.01 | 1.00 / 1.00 |
| Badeend | 4953.21 | 7096.50 | 16456 | 1.01 / 1.00 | 70.94 / 146.93 |
| Trees | 1423.15 | 7855.48 | 464 | 0.29 / 0.03 | 20.38 / 4.14 |

### 集合

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 22804.49 | 216805.35 | 5704 | 1.25 / 0.99 | 0.27 / 0.04 |
| BCL FrozenSet | 237841.34 | 126259.57 | 175304 | 13.06 / 30.31 | 2.86 / 1.12 |
| **ValueSet** | 18213.03 | 38933.95 | 5784 | 1.00 / 1.00 | 0.22 / 0.04 |
| **ValueHashSet** | 83244.56 | 237235.46 | 155880 | 4.57 / 26.95 | 1.00 / 1.00 |
| Badeend | 138075.00 | 928291.38 | 77896 | 7.58 / 13.47 | 1.66 / 0.50 |
| Trees | 146222.87 | 246575.34 | 4808 | 8.03 / 0.83 | 1.76 / 0.03 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 6084620.83 | 10699282.07 | 229456 | 0.94 / 1.00 | 22.58 / 2.94 |
| BCL FrozenSet | 504914.83 | 553761.52 | 175240 | 0.08 / 0.76 | 1.87 / 2.25 |
| **ValueSet** | 6481408.45 | 44848864.45 | 229488 | 1.00 / 1.00 | 24.05 / 2.94 |
| **ValueHashSet** | 269463.68 | 656683.90 | 77968 | 0.04 / 0.34 | 1.00 / 1.00 |
| Badeend | 214545.93 | 786228.85 | 77896 | 0.03 / 0.34 | 0.80 / 1.00 |
| Trees | 75409735.60 | 46547218.25 | 344240 | 11.63 / 1.50 | 279.85 / 4.42 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 460445.09 | 1536797.84 | 0 | 1.24 / — | 10.35 / — |
| BCL FrozenSet | 7117.14 | 6212.78 | 0 | 0.02 / — | 0.16 / — |
| **ValueSet** | 370742.74 | 60484.41 | 0 | 1.00 / — | 8.34 / — |
| **ValueHashSet** | 44476.14 | 87725.60 | 0 | 0.12 / — | 1.00 / — |
| Badeend | 18566.50 | 16777.38 | 0 | 0.05 / — | 0.42 / — |
| Trees | 360287.27 | 893451.95 | 0 | 0.97 / — | 8.10 / — |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 4821024.60 | 13088509.52 | 78040 | 1.23 / — | 64.00 / — |
| BCL FrozenSet | 40239.09 | 90815.75 | 0 | 0.01 / — | 0.53 / — |
| **ValueSet** | 3914496.03 | 14168212.64 | 0 | 1.00 / — | 51.97 / — |
| **ValueHashSet** | 75326.86 | 421310.39 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 48351.03 | 80288.15 | 0 | 0.01 / — | 0.64 / — |
| Trees | 6017833.92 | 10348427.57 | 131757 | 1.54 / — | 79.89 / — |

**集合検索（成功率50%）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 56.80 | 155.83 | 0 | 0.91 / — | 1.36 / — |
| BCL FrozenSet | 6.98 | 4.69 | 0 | 0.11 / — | 0.17 / — |
| **ValueSet** | 62.52 | 498.69 | 0 | 1.00 / — | 1.50 / — |
| **ValueHashSet** | 41.79 | 332.54 | 0 | 0.67 / — | 1.00 / — |
| Badeend | 8.32 | 11.41 | 0 | 0.13 / — | 0.20 / — |
| Trees | 1326.99 | 2432.76 | 104 | 21.23 / — | 31.76 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 1283.04 | 4017.31 | 832 | 0.88 / 0.96 | 0.05 / 0.01 |
| BCL FrozenSet | 323285.55 | 1372429.34 | 175248 | 221.74 / 202.83 | 12.41 / 2.25 |
| **ValueSet** | 1457.95 | 5121.24 | 864 | 1.00 / 1.00 | 0.06 / 0.01 |
| **ValueHashSet** | 26058.31 | 68204.60 | 77936 | 17.87 / 90.20 | 1.00 / 1.00 |
| Badeend | 119320.96 | 221549.27 | 77896 | 81.84 / 90.16 | 4.58 / 1.00 |
| Trees | 10696.63 | 20225.52 | 856 | 7.34 / 0.99 | 0.41 / 0.01 |

### 辞書

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 8708.39 | 35435.57 | 3176 | 0.48 / 0.96 | 0.05 / 0.02 |
| BCL FrozenDictionary | 480686.29 | 1115012.81 | 243904 | 26.67 / 73.47 | 2.62 / 1.25 |
| **ValueDictionary** | 18026.50 | 64945.91 | 3320 | 1.00 / 1.00 | 0.10 / 0.02 |
| **ValueHashDictionary** | 183592.36 | 52828.73 | 195217 | 10.18 / 58.80 | 1.00 / 1.00 |
| Badeend (reusable) | 208413.36 | 247514.38 | 194672 | 11.56 / 58.64 | 1.14 / 1.00 |
| ImTools | 25357.06 | 284212.56 | 5080 | 1.41 / 1.53 | 0.14 / 0.03 |
| Trees | 1032928.01 | 3630072.62 | 11584 | 57.30 / 3.49 | 5.63 / 0.06 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 3727789.67 | 3660034.49 | 229448 | 1.55 / 1.00 | 20.86 / 2.35 |
| BCL FrozenDictionary | 1697099.69 | 9136906.70 | 469185 | 0.71 / 2.04 | 9.50 / 4.82 |
| **ValueDictionary** | 2397640.76 | 3823598.77 | 229480 | 1.00 / 1.00 | 13.42 / 2.36 |
| **ValueHashDictionary** | 178671.97 | 650608.36 | 97432 | 0.07 / 0.42 | 1.00 / 1.00 |
| Badeend | 61868.57 | 87204.56 | 97336 | 0.03 / 0.42 | 0.35 / 1.00 |
| ImTools | 4347248.11 | 159375.13 | 1359120 | 1.81 / 5.92 | 24.33 / 13.95 |
| Trees | 13115006.73 | 47978824.38 | 390232 | 5.47 / 1.70 | 73.40 / 4.01 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 232026.64 | 726562.08 | 0 | 1.32 / — | 27.09 / — |
| BCL FrozenDictionary | 8958.23 | 6702.93 | 0 | 0.05 / — | 1.05 / — |
| **ValueDictionary** | 176246.69 | 87756.93 | 0 | 1.00 / — | 20.58 / — |
| **ValueHashDictionary** | 8565.14 | 17503.86 | 0 | 0.05 / — | 1.00 / — |
| Badeend | 8813.86 | 6708.49 | 0 | 0.05 / — | 1.03 / — |
| ImTools | 456470.83 | 5199720.46 | 176 | 2.59 / — | 53.29 / — |
| Trees | 240831.41 | 479228.74 | 0 | 1.37 / — | 28.12 / — |

**キー検索（成功率50%）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 42.35 | 7.86 | 0 | 0.74 / — | 6.93 / — |
| BCL FrozenDictionary | 7.88 | 6.87 | 0 | 0.14 / — | 1.29 / — |
| **ValueDictionary** | 57.47 | 228.02 | 0 | 1.00 / — | 9.41 / — |
| **ValueHashDictionary** | 6.11 | 9.75 | 0 | 0.11 / — | 1.00 / — |
| Badeend | 5.99 | 3.84 | 0 | 0.10 / — | 0.98 / — |
| ImTools | 42.81 | 170.30 | 0 | 0.74 / — | 7.01 / — |
| Trees | 1017.43 | 4539.44 | 136 | 17.70 / — | 166.55 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 368.23 | 362.41 | 432 | 0.81 / 0.93 | 0.01 / <0.01 |
| BCL FrozenDictionary | 211104.40 | 1062088.41 | 243904 | 467.04 / 525.66 | 5.54 / 2.50 |
| **ValueDictionary** | 452.01 | 2149.88 | 464 | 1.00 / 1.00 | 0.01 / <0.01 |
| **ValueHashDictionary** | 38103.12 | 71083.58 | 97400 | 84.30 / 209.91 | 1.00 / 1.00 |
| Badeend | 60661.52 | 286172.59 | 97336 | 134.20 / 209.78 | 1.59 / 1.00 |
| ImTools | 181.61 | 660.34 | 200 | 0.40 / 0.43 | <0.01 / <0.01 |
| Trees | 6693.90 | 11844.33 | 1824 | 14.81 / 3.93 | 0.18 / 0.02 |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1118522.49 | 592469.93 | 0 | 1.07 / — | 44.34 / — |
| BCL FrozenDictionary | 20393.89 | 732.62 | 0 | 0.02 / — | 0.81 / — |
| **ValueDictionary** | 1044784.19 | 1397681.58 | 0 | 1.00 / — | 41.41 / — |
| **ValueHashDictionary** | 25228.30 | 5340.83 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 205460.49 | 1975512.44 | 0 | 0.20 / — | 8.14 / — |
| ImTools | 804053.60 | 2190315.82 | 176 | 0.77 / — | 31.87 / — |
| Trees | 3723228.45 | 3848364.86 | 525088 | 3.56 / — | 147.58 / — |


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

[辞書の保持量の全試行](../benchmark-retained-9ba7f3d.json)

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
