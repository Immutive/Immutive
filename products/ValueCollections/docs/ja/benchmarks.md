# ベンチマークと競合比較

[English](../en/benchmarks.md) · [計算量仕様](complexity.md) · [旧142ケースCSV](../benchmark-results-49669180104.csv)

[競合比較 CSV](../benchmark-results-27fd8eb-competitive.csv) · [27fd8eb](https://github.com/Immutive/Immutive/tree/27fd8eb4a6cef21af92fc280d1e9c7e83dfdd5a3543d2f43b82fa0edf40e5fca/products/ValueCollections)

## 測定条件

2026-12-29、共有 Linux x64、Intel Xeon Platinum 8573C、SDK 10.0.405、.NET 10.0.16、BenchmarkDotNet 0.15.8。列には 0 から 4,095 までの整数を昇順で使いました。集合の要素と辞書のキーには、乱数のシードを 42 に固定して並べ替えた同じ 4,096 個の整数を使いました。検索は64操作を1操作に換算し、辞書と集合のヒット率は50%。一括更新は16回の編集と最終スナップショットの生成。等価比較には同じ内容の別の値を使用。競合は BCL、Badeend.ValueCollections 0.3.2、ImTools.dll 4.0.0、TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74。

三つの比較を CPU 3 に固定して順に実行しました。各ケースは起動1回、準備3回、計測3回です。CSV に表の114件と実装経路や出力契約を変えた11件を収録しました。125件のうち99件で99.9%信頼区間の半幅が平均を超えました。この共有環境での少数試行から速度の順位を判断することはできません。

ValueLookup の変更は、初回追記を含めて[受注アプリで別途測定](https://github.com/Immutive/Immutive/blob/c1f56f66eff3ea0b92ea96b8fa78eadda20a4b67aa48e443778a4a902952bf4a/examples/BusinessDataManagement/equivalent/README.md)しました。下表は列・集合・辞書の比較です。[前回の比較](../benchmark-results-bf5b819-competitive.csv) ・ [前回の保持量](../benchmark-retained-bf5b819.json)

```sh
DOTNET_PROCESSOR_COUNT=1 taskset -c 3 python3 -B benchmarks/run.py smoke
DOTNET_PROCESSOR_COUNT=1 taskset -c 3 python3 -B benchmarks/run.py retained --profile competitive-dictionary
DOTNET_PROCESSOR_COUNT=1 taskset -c 3 python3 -B benchmarks/run.py measure --profile competitive-dictionary --job short
DOTNET_PROCESSOR_COUNT=1 taskset -c 3 python3 -B benchmarks/run.py measure --profile competitive-sequence --job short
DOTNET_PROCESSOR_COUNT=1 taskset -c 3 python3 -B benchmarks/run.py measure --profile competitive-set --job short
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
| BCL ImmutableArray | 5174.76 | 18375.37 | 16440 | 0.57 / 0.50 | 1.41 / 12.61 |
| BCL ImmutableList | 1973.63 | 4183.11 | 1176 | 0.22 / 0.04 | 0.54 / 0.90 |
| **ValueArray** | 9091.12 | 15216.93 | 32888 | 1.00 / 1.00 | 2.47 / 25.22 |
| **ValueList** | 3673.64 | 11815.61 | 1304 | 0.40 / 0.04 | 1.00 / 1.00 |
| Badeend | 5871.02 | 27585.07 | 16456 | 0.65 / 0.50 | 1.60 / 12.62 |
| Trees | 11881.06 | 13074.25 | 560 | 1.31 / 0.02 | 3.23 / 0.43 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 4116.63 | 1556.03 | 16408 | 0.58 / 1.00 | 0.03 / 0.08 |
| BCL ImmutableList | 142466.71 | 277558.61 | 196632 | 20.09 / 11.95 | 0.93 / 1.00 |
| **ValueArray** | 7092.88 | 18437.88 | 16448 | 1.00 / 1.00 | 0.05 / 0.08 |
| **ValueList** | 152991.51 | 146646.69 | 196672 | 21.57 / 11.96 | 1.00 / 1.00 |
| Badeend | 5371.48 | 1560.79 | 16456 | 0.76 / 1.00 | 0.04 / 0.08 |
| Trees | 941177.89 | 8392299.05 | 45776 | 132.69 / 2.78 | 6.15 / 0.23 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 4829.48 | 17539.46 | 0 | 0.89 / — | 0.05 / — |
| BCL ImmutableList | 94287.05 | 413363.02 | 0 | 17.45 / — | 0.91 / — |
| **ValueArray** | 5404.05 | 24158.42 | 0 | 1.00 / — | 0.05 / — |
| **ValueList** | 103153.73 | 326592.97 | 0 | 19.09 / — | 1.00 / — |
| Badeend | 5210.90 | 2432.81 | 0 | 0.96 / — | 0.05 / — |
| Trees | 199006.51 | 1208394.69 | 0 | 36.83 / — | 1.93 / — |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1019.35 | 5750.73 | 0 | 0.41 / — | <0.01 / — |
| BCL ImmutableList | 1147384.15 | 3202564.16 | 0 | 457.69 / — | 4.12 / — |
| **ValueArray** | 2506.91 | 24170.24 | 0 | 1.00 / — | 0.01 / — |
| **ValueList** | 278541.24 | 315603.06 | 0 | 111.11 / — | 1.00 / — |
| Badeend | 1836.04 | 9748.86 | 0 | 0.73 / — | 0.01 / — |
| Trees | 2399776.45 | 2800705.99 | 0 | 957.26 / — | 8.62 / — |

**インデックス参照（1回当たり）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1.15 | 3.22 | 0 | 0.53 / — | 0.02 / — |
| BCL ImmutableList | 34.83 | 44.74 | 0 | 16.23 / — | 0.59 / — |
| **ValueArray** | 2.15 | 8.25 | 0 | 1.00 / — | 0.04 / — |
| **ValueList** | 59.07 | 242.13 | 0 | 27.53 / — | 1.00 / — |
| Badeend | 1.87 | 1.82 | 0 | 0.87 / — | 0.03 / — |
| Trees | 175.95 | 124.38 | 0 | 82.00 / — | 2.98 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 4743.33 | 19350.88 | 16408 | 0.86 / 1.00 | 31.05 / 146.50 |
| BCL ImmutableList | 71.74 | 101.99 | 72 | 0.01 / <0.01 | 0.47 / 0.64 |
| **ValueArray** | 5483.83 | 5759.08 | 16448 | 1.00 / 1.00 | 35.89 / 146.86 |
| **ValueList** | 152.79 | 77.76 | 112 | 0.03 / 0.01 | 1.00 / 1.00 |
| Badeend | 5577.84 | 3640.95 | 16456 | 1.02 / 1.00 | 36.51 / 146.93 |
| Trees | 3471.97 | 30197.86 | 464 | 0.63 / 0.03 | 22.72 / 4.14 |

### 集合

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 23527.83 | 48893.42 | 5704 | 2.70 / 0.99 | 0.41 / 0.04 |
| BCL FrozenSet | 193903.33 | 309184.50 | 175304 | 22.21 / 30.31 | 3.35 / 1.12 |
| **ValueSet** | 8729.00 | 8338.52 | 5784 | 1.00 / 1.00 | 0.15 / 0.04 |
| **ValueHashSet** | 57854.57 | 181517.02 | 155880 | 6.63 / 26.95 | 1.00 / 1.00 |
| Badeend | 53991.94 | 76869.01 | 77896 | 6.19 / 13.47 | 0.93 / 0.50 |
| Trees | 43088.43 | 99432.67 | 4808 | 4.94 / 0.83 | 0.74 / 0.03 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 4083272.97 | 16404982.29 | 229456 | 1.01 / 1.00 | 62.96 / 2.94 |
| BCL FrozenSet | 288143.65 | 1385477.67 | 175241 | 0.07 / 0.76 | 4.44 / 2.25 |
| **ValueSet** | 4038336.13 | 5903936.16 | 229488 | 1.00 / 1.00 | 62.26 / 2.94 |
| **ValueHashSet** | 64858.33 | 15372.60 | 77936 | 0.02 / 0.34 | 1.00 / 1.00 |
| Badeend | 40892.75 | 73009.33 | 77896 | 0.01 / 0.34 | 0.63 / 1.00 |
| Trees | 10338585.59 | 19142960.73 | 344240 | 2.56 / 1.50 | 159.40 / 4.42 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 159526.06 | 151112.35 | 1 | 0.79 / — | 23.91 / — |
| BCL FrozenSet | 12290.21 | 140562.99 | 0 | 0.06 / — | 1.84 / — |
| **ValueSet** | 203043.02 | 190403.37 | 0 | 1.00 / — | 30.43 / — |
| **ValueHashSet** | 6671.85 | 2847.90 | 0 | 0.03 / — | 1.00 / — |
| Badeend | 8314.96 | 9116.15 | 0 | 0.04 / — | 1.25 / — |
| Trees | 255993.54 | 490510.50 | 0 | 1.26 / — | 38.37 / — |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 4332088.59 | 9705532.46 | 78040 | 1.85 / — | 119.44 / — |
| BCL FrozenSet | 162459.09 | 1028988.67 | 0 | 0.07 / — | 4.48 / — |
| **ValueSet** | 2340175.42 | 8456125.06 | 0 | 1.00 / — | 64.52 / — |
| **ValueHashSet** | 36269.13 | 145083.80 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 28165.14 | 194486.14 | 0 | 0.01 / — | 0.78 / — |
| Trees | 3822132.00 | 5205658.48 | 131752 | 1.63 / — | 105.38 / — |

**集合検索（成功率50%）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 35.51 | 76.20 | 0 | 0.59 / — | 6.08 / — |
| BCL FrozenSet | 4.99 | 24.46 | 0 | 0.08 / — | 0.85 / — |
| **ValueSet** | 60.18 | 245.46 | 0 | 1.00 / — | 10.30 / — |
| **ValueHashSet** | 5.84 | 5.39 | 0 | 0.10 / — | 1.00 / — |
| Badeend | 3.65 | 3.51 | 0 | 0.06 / — | 0.62 / — |
| Trees | 652.41 | 1282.03 | 136 | 10.84 / — | 111.67 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 1307.56 | 1677.06 | 832 | 1.97 / 0.96 | 0.07 / 0.01 |
| BCL FrozenSet | 141643.86 | 498175.36 | 175248 | 213.50 / 202.83 | 7.19 / 2.25 |
| **ValueSet** | 663.42 | 1720.43 | 864 | 1.00 / 1.00 | 0.03 / 0.01 |
| **ValueHashSet** | 19702.84 | 54769.21 | 77936 | 29.70 / 90.20 | 1.00 / 1.00 |
| Badeend | 37676.16 | 25188.94 | 77896 | 56.79 / 90.16 | 1.91 / 1.00 |
| Trees | 2104.53 | 1385.97 | 824 | 3.17 / 0.95 | 0.11 / 0.01 |

### 辞書

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 3714.86 | 4592.40 | 3176 | 0.64 / 0.96 | 0.04 / 0.02 |
| BCL FrozenDictionary | 425312.29 | 575010.04 | 243904 | 73.56 / 73.47 | 4.13 / 1.25 |
| **ValueDictionary** | 5781.69 | 20844.26 | 3320 | 1.00 / 1.00 | 0.06 / 0.02 |
| **ValueHashDictionary** | 102898.96 | 167703.68 | 194833 | 17.80 / 58.68 | 1.00 / 1.00 |
| Badeend (reusable) | 143382.88 | 597855.70 | 194672 | 24.80 / 58.64 | 1.39 / 1.00 |
| ImTools | 8041.53 | 20435.32 | 5080 | 1.39 / 1.53 | 0.08 / 0.03 |
| Trees | 346560.44 | 1132952.40 | 11584 | 59.94 / 3.49 | 3.37 / 0.06 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 2603420.33 | 5677331.60 | 229448 | 1.04 / 1.00 | 28.22 / 2.36 |
| BCL FrozenDictionary | 635942.31 | 878525.71 | 469185 | 0.26 / 2.04 | 6.89 / 4.82 |
| **ValueDictionary** | 2492048.18 | 5630674.45 | 229480 | 1.00 / 1.00 | 27.01 / 2.36 |
| **ValueHashDictionary** | 92254.64 | 155283.63 | 97400 | 0.04 / 0.42 | 1.00 / 1.00 |
| Badeend | 65638.85 | 24270.29 | 97336 | 0.03 / 0.42 | 0.71 / 1.00 |
| ImTools | 3785965.21 | 11352834.18 | 1359120 | 1.52 / 5.92 | 41.04 / 13.95 |
| Trees | 15854797.46 | 12668187.40 | 390232 | 6.36 / 1.70 | 171.86 / 4.01 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 193979.65 | 596627.88 | 0 | 0.35 / — | 17.92 / — |
| BCL FrozenDictionary | 10935.34 | 17556.48 | 0 | 0.02 / — | 1.01 / — |
| **ValueDictionary** | 561122.55 | 1641746.55 | 0 | 1.00 / — | 51.84 / — |
| **ValueHashDictionary** | 10824.87 | 35461.07 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 11995.81 | 70233.62 | 0 | 0.02 / — | 1.11 / — |
| ImTools | 166903.77 | 163557.93 | 176 | 0.30 / — | 15.42 / — |
| Trees | 290007.32 | 757630.73 | 0 | 0.52 / — | 26.79 / — |

**キー検索（成功率50%）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 39.96 | 56.44 | 0 | 0.81 / — | 5.92 / — |
| BCL FrozenDictionary | 7.14 | 14.97 | 0 | 0.15 / — | 1.06 / — |
| **ValueDictionary** | 49.16 | 254.59 | 0 | 1.00 / — | 7.29 / — |
| **ValueHashDictionary** | 6.75 | 4.20 | 0 | 0.14 / — | 1.00 / — |
| Badeend | 7.68 | 7.03 | 0 | 0.16 / — | 1.14 / — |
| ImTools | 51.13 | 19.44 | 0 | 1.04 / — | 7.58 / — |
| Trees | 1027.88 | 2177.67 | 136 | 20.91 / — | 152.38 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1645.11 | 7164.69 | 432 | 0.79 / 0.93 | 0.03 / <0.01 |
| BCL FrozenDictionary | 831176.95 | 2960909.26 | 243904 | 399.76 / 525.66 | 16.08 / 2.50 |
| **ValueDictionary** | 2079.21 | 18113.86 | 464 | 1.00 / 1.00 | 0.04 / <0.01 |
| **ValueHashDictionary** | 51683.24 | 82924.24 | 97400 | 24.86 / 209.91 | 1.00 / 1.00 |
| Badeend | 96229.41 | 339540.74 | 97336 | 46.28 / 209.78 | 1.86 / 1.00 |
| ImTools | 343.44 | 815.28 | 200 | 0.17 / 0.43 | 0.01 / <0.01 |
| Trees | 33347.29 | 214027.91 | 1888 | 16.04 / 4.07 | 0.65 / 0.02 |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 3959802.60 | 2733246.01 | 0 | 3.20 / — | 119.98 / — |
| BCL FrozenDictionary | 31694.61 | 90998.40 | 0 | 0.03 / — | 0.96 / — |
| **ValueDictionary** | 1236272.57 | 5715190.50 | 0 | 1.00 / — | 37.46 / — |
| **ValueHashDictionary** | 33003.90 | 62077.92 | 0 | 0.03 / — | 1.00 / — |
| Badeend | 39748.17 | 41799.13 | 0 | 0.03 / — | 1.20 / — |
| ImTools | 1282556.65 | 7301954.16 | 176 | 1.04 / — | 38.86 / — |
| Trees | 4891066.85 | 1712532.63 | 557056 | 3.96 / — | 148.20 / — |


<!-- competitive:end -->

## 保持メモリ

4096件、64更新後、強制GC前後のmanaged heap差分の5回中央値。ピークや累積割当ではない。

| Implementation | Latest only (B) | All 65 (B) |
|---|---:|---:|
| BCL Immutable | 229448 | 257736 |
| BCL Frozen | 113752 | 7392344 |
| ValueDictionary | 229480 | 259792 |
| ValueHashDictionary | 97432 | 6328376 |
| Badeend | 97368 | 6324240 |
| ImTools | 197680 | 233952 |
| Trees | 128568 | 190608 |

[辞書の保持量の全試行](../benchmark-retained-27fd8eb.json)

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
