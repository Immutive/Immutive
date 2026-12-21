# ベンチマークと競合比較

[English](../en/benchmarks.md) · [計算量仕様](complexity.md) · [旧142ケースCSV](../benchmark-results-49669180104.csv)

[最新競合CSV](../benchmark-results-50022650896-competitive.csv) · [CI](https://github.com/Immutive/ValueCollections/actions/runs/50022650896)

## 測定条件

2026-12-17の開発時測定。基準run 50022650896、候補コード 771b5a65、.NET 10.0.16、SDK 10.0.405、BenchmarkDotNet 0.15.8、Linux x64。競合はBCL、Badeend.ValueCollections 0.3.2、ImTools.dll 4.0.0、TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74。ShortRunはlaunch 1、warmup 3、measurement 3。Errorは99.9%信頼区間の半幅。runner CPU：competitive-sequence: Intel Xeon 6973P-C; competitive-dictionary: AMD EPYC 7763; competitive-set: INTEL XEON PLATINUM 8573C; ordered: Intel Xeon 6975P-C; analysis: Intel Xeon 6975P-C; equality-paths: INTEL XEON PLATINUM 8573C; ownership: AMD EPYC 7763。競合比較は4096件のint、seed42、検索は64操作を1操作へ換算（辞書・集合のhit率50%）。バッチは16編集と最終snapshot生成、等価比較は独立した同内容の比較。BCLの参照等価性とは比較しない。異なるCPU間の倍率は算出しない。測定対象のmerge commitは[07e5457c](https://github.com/Immutive/ValueCollections/commit/07e5457cde104e0793727fe7ab8a889fd6d06df2e5ae7f43be3e305fedd6a626)。候補 771b5a65 とtree全体が同一。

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
| BCL ImmutableArray | 1944.31 | 532.74 | 16440 | 0.53 / 0.50 | 2.25 / 13.01 |
| BCL ImmutableList | 821.56 | 55.97 | 1176 | 0.23 / 0.04 | 0.95 / 0.93 |
| **ValueArray** | 3640.07 | 2217.93 | 32888 | 1.00 / 1.00 | 4.21 / 26.02 |
| **ValueList** | 864.63 | 429.98 | 1264 | 0.24 / 0.04 | 1.00 / 1.00 |
| Badeend | 1659.81 | 1322.92 | 16456 | 0.46 / 0.50 | 1.92 / 13.02 |
| Trees | 1389.79 | 302.97 | 520 | 0.38 / 0.02 | 1.61 / 0.41 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1709.24 | 944.93 | 16408 | 0.93 / 1.00 | 0.03 / 0.08 |
| BCL ImmutableList | 55299.45 | 6705.74 | 196632 | 30.23 / 11.95 | 1.03 / 1.00 |
| **ValueArray** | 1829.19 | 3005.44 | 16448 | 1.00 / 1.00 | 0.03 / 0.08 |
| **ValueList** | 53900.98 | 26625.24 | 196672 | 29.47 / 11.96 | 1.00 / 1.00 |
| Badeend | 1457.53 | 2032.81 | 16456 | 0.80 / 1.00 | 0.03 / 0.08 |
| Trees | 91627.15 | 64178.52 | 45776 | 50.09 / 2.78 | 1.70 / 0.23 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1632.06 | 1125.98 | 0 | 1.00 / — | 0.06 / — |
| BCL ImmutableList | 26083.83 | 2250.71 | 0 | 15.95 / — | 0.95 / — |
| **ValueArray** | 1635.14 | 202.93 | 0 | 1.00 / — | 0.06 / — |
| **ValueList** | 27428.69 | 7532.85 | 0 | 16.77 / — | 1.00 / — |
| Badeend | 1897.94 | 1459.79 | 0 | 1.16 / — | 0.07 / — |
| Trees | 48654.23 | 48659.46 | 0 | 29.76 / — | 1.77 / — |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 195.54 | 22.83 | 0 | 1.45 / — | <0.01 / — |
| BCL ImmutableList | 296934.81 | 57863.48 | 0 | 2195.53 / — | 3.92 / — |
| **ValueArray** | 135.25 | 19.89 | 0 | 1.00 / — | <0.01 / — |
| **ValueList** | 75699.36 | 26664.28 | 0 | 559.72 / — | 1.00 / — |
| Badeend | 188.68 | 28.57 | 0 | 1.40 / — | <0.01 / — |
| Trees | 520704.02 | 30768.93 | 0 | 3850.07 / — | 6.88 / — |

**インデックス参照（1回当たり）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 0.54 | 0.33 | 0 | 1.00 / — | 0.07 / — |
| BCL ImmutableList | 8.82 | 6.09 | 0 | 16.40 / — | 1.08 / — |
| **ValueArray** | 0.54 | 0.22 | 0 | 1.00 / — | 0.07 / — |
| **ValueList** | 8.17 | 3.27 | 0 | 15.19 / — | 1.00 / — |
| Badeend | 0.76 | 0.19 | 0 | 1.41 / — | 0.09 / — |
| Trees | 53.04 | 30.88 | 0 | 98.60 / — | 6.49 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1218.92 | 798.69 | 16408 | 0.74 / 1.00 | 39.91 / 146.50 |
| BCL ImmutableList | 21.23 | 2.43 | 72 | 0.01 / <0.01 | 0.70 / 0.64 |
| **ValueArray** | 1636.55 | 794.32 | 16448 | 1.00 / 1.00 | 53.59 / 146.86 |
| **ValueList** | 30.54 | 12.63 | 112 | 0.02 / 0.01 | 1.00 / 1.00 |
| Badeend | 1628.70 | 465.62 | 16456 | 1.00 / 1.00 | 53.33 / 146.93 |
| Trees | 560.63 | 328.62 | 464 | 0.34 / 0.03 | 18.36 / 4.14 |

### 集合

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 2961.35 | 541.39 | 5704 | 0.95 / 0.99 | 0.45 / 0.04 |
| BCL FrozenSet | 60241.12 | 9486.96 | 175304 | 19.37 / 30.31 | 9.09 / 1.12 |
| **ValueSet** | 3110.09 | 155.47 | 5784 | 1.00 / 1.00 | 0.47 / 0.04 |
| **ValueHashSet** | 6628.94 | 3404.18 | 155880 | 2.13 / 26.95 | 1.00 / 1.00 |
| Badeend | 15374.50 | 2903.01 | 77896 | 4.94 / 13.47 | 2.32 / 0.50 |
| Trees | 13433.70 | 822.79 | 4776 | 4.32 / 0.83 | 2.03 / 0.03 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 836320.56 | 67780.23 | 229456 | 1.01 / 1.00 | 50.89 / 2.94 |
| BCL FrozenSet | 56076.90 | 8863.42 | 175208 | 0.07 / 0.76 | 3.41 / 2.25 |
| **ValueSet** | 831969.59 | 43143.25 | 229488 | 1.00 / 1.00 | 50.63 / 2.94 |
| **ValueHashSet** | 16432.83 | 4821.04 | 77936 | 0.02 / 0.34 | 1.00 / 1.00 |
| Badeend | 12658.43 | 7527.05 | 77896 | 0.02 / 0.34 | 0.77 / 1.00 |
| Trees | 3297270.77 | 152404.25 | 344240 | 3.96 / 1.50 | 200.65 / 4.42 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 59675.07 | 2288.11 | 0 | 1.03 / — | 20.21 / — |
| BCL FrozenSet | 1560.57 | 57.66 | 0 | 0.03 / — | 0.53 / — |
| **ValueSet** | 58091.43 | 13190.71 | 0 | 1.00 / — | 19.67 / — |
| **ValueHashSet** | 2953.39 | 178.33 | 0 | 0.05 / — | 1.00 / — |
| Badeend | 3335.81 | 817.76 | 0 | 0.06 / — | 1.13 / — |
| Trees | 79999.26 | 2773.83 | 0 | 1.38 / — | 27.09 / — |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 850739.51 | 74214.09 | 78040 | 1.03 / — | 70.23 / — |
| BCL FrozenSet | 7182.01 | 557.70 | 0 | 0.01 / — | 0.59 / — |
| **ValueSet** | 829044.80 | 228382.54 | 0 | 1.00 / — | 68.44 / — |
| **ValueHashSet** | 12113.69 | 3122.47 | 0 | 0.01 / — | 1.00 / — |
| Badeend | 9425.79 | 2550.92 | 0 | 0.01 / — | 0.78 / — |
| Trees | 1631050.03 | 45183.70 | 131752 | 1.97 / — | 134.65 / — |

**集合検索（成功率50%）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 11.51 | 0.54 | 0 | 0.83 / — | 5.51 / — |
| BCL FrozenSet | 1.81 | 0.11 | 0 | 0.13 / — | 0.86 / — |
| **ValueSet** | 13.95 | 0.75 | 0 | 1.00 / — | 6.67 / — |
| **ValueHashSet** | 2.09 | 0.07 | 0 | 0.15 / — | 1.00 / — |
| Badeend | 1.76 | 0.25 | 0 | 0.13 / — | 0.84 / — |
| Trees | 302.29 | 7.71 | 136 | 21.67 / — | 144.58 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 261.93 | 95.51 | 832 | 0.93 / 0.96 | 0.08 / 0.01 |
| BCL FrozenSet | 62427.35 | 12080.54 | 175248 | 222.68 / 202.83 | 19.27 / 2.25 |
| **ValueSet** | 280.34 | 53.16 | 864 | 1.00 / 1.00 | 0.09 / 0.01 |
| **ValueHashSet** | 3240.30 | 392.80 | 77936 | 11.56 / 90.20 | 1.00 / 1.00 |
| Badeend | 15530.09 | 2787.05 | 77896 | 55.40 / 90.16 | 4.79 / 1.00 |
| Trees | 1138.12 | 37.78 | 824 | 4.06 / 0.95 | 0.35 / 0.01 |

### 辞書

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1933.33 | 592.50 | 3176 | 0.96 / 0.96 | 0.03 / 0.02 |
| BCL FrozenDictionary | 91379.02 | 52943.64 | 243904 | 45.16 / 73.47 | 1.48 / 1.25 |
| **ValueDictionary** | 2023.31 | 644.45 | 3320 | 1.00 / 1.00 | 0.03 / 0.02 |
| **ValueHashDictionary** | 61664.09 | 10554.07 | 194837 | 30.48 / 58.69 | 1.00 / 1.00 |
| Badeend (reusable) | 39468.76 | 3418.64 | 194672 | 19.51 / 58.64 | 0.64 / 1.00 |
| ImTools | 2140.62 | 638.59 | 5080 | 1.06 / 1.53 | 0.03 / 0.03 |
| Trees | 43143.53 | 2467.88 | 11552 | 21.32 / 3.48 | 0.70 / 0.06 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 912688.09 | 54595.40 | 229448 | 1.00 / 1.00 | 27.96 / 2.36 |
| BCL FrozenDictionary | 178699.32 | 33189.55 | 469186 | 0.20 / 2.04 | 5.48 / 4.82 |
| **ValueDictionary** | 912243.40 | 115498.11 | 229480 | 1.00 / 1.00 | 27.95 / 2.36 |
| **ValueHashDictionary** | 32639.09 | 8784.39 | 97400 | 0.04 / 0.42 | 1.00 / 1.00 |
| Badeend | 21049.61 | 6989.12 | 97336 | 0.02 / 0.42 | 0.64 / 1.00 |
| ImTools | 1224648.87 | 102727.33 | 1359120 | 1.34 / 5.92 | 37.52 / 13.95 |
| Trees | 4610953.34 | 1191004.04 | 390232 | 5.05 / 1.70 | 141.27 / 4.01 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 86357.48 | 10360.23 | 0 | 0.58 / — | 22.38 / — |
| BCL FrozenDictionary | 6371.42 | 67.37 | 0 | 0.04 / — | 1.65 / — |
| **ValueDictionary** | 149585.21 | 1217.47 | 0 | 1.00 / — | 38.76 / — |
| **ValueHashDictionary** | 3858.87 | 391.03 | 0 | 0.03 / — | 1.00 / — |
| Badeend | 4297.65 | 149.57 | 0 | 0.03 / — | 1.11 / — |
| ImTools | 82497.33 | 18991.58 | 176 | 0.55 / — | 21.38 / — |
| Trees | 79950.55 | 2998.74 | 0 | 0.53 / — | 20.72 / — |

**キー検索（成功率50%）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 14.35 | 4.98 | 0 | 1.00 / — | 4.38 / — |
| BCL FrozenDictionary | 3.15 | 0.18 | 0 | 0.22 / — | 0.96 / — |
| **ValueDictionary** | 14.28 | 0.26 | 0 | 1.00 / — | 4.36 / — |
| **ValueHashDictionary** | 3.28 | 0.20 | 0 | 0.23 / — | 1.00 / — |
| Badeend | 2.39 | 0.20 | 0 | 0.17 / — | 0.73 / — |
| ImTools | 24.60 | 0.38 | 0 | 1.72 / — | 7.51 / — |
| Trees | 529.25 | 41.37 | 136 | 37.05 / — | 161.49 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 197.22 | 31.03 | 432 | 1.01 / 0.93 | 0.01 / <0.01 |
| BCL FrozenDictionary | 91144.10 | 9504.28 | 243904 | 465.50 / 525.66 | 2.87 / 2.50 |
| **ValueDictionary** | 195.80 | 28.64 | 464 | 1.00 / 1.00 | 0.01 / <0.01 |
| **ValueHashDictionary** | 31811.90 | 9491.57 | 97400 | 162.47 / 209.91 | 1.00 / 1.00 |
| Badeend | 25048.31 | 2969.93 | 97336 | 127.93 / 209.78 | 0.79 / 1.00 |
| ImTools | 67.31 | 7.12 | 200 | 0.34 / 0.43 | <0.01 / <0.01 |
| Trees | 2844.25 | 66.36 | 1824 | 14.53 / 3.93 | 0.09 / 0.02 |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 290423.33 | 5878.53 | 0 | 0.97 / — | 15.96 / — |
| BCL FrozenDictionary | 15389.39 | 1208.01 | 0 | 0.05 / — | 0.85 / — |
| **ValueDictionary** | 298392.17 | 39701.58 | 0 | 1.00 / — | 16.40 / — |
| **ValueHashDictionary** | 18193.64 | 2779.36 | 0 | 0.06 / — | 1.00 / — |
| Badeend | 13735.21 | 7875.08 | 0 | 0.05 / — | 0.75 / — |
| ImTools | 346674.81 | 40424.74 | 176 | 1.16 / — | 19.05 / — |
| Trees | 2046787.51 | 500635.92 | 557056 | 6.86 / — | 112.50 / — |

<!-- competitive:end -->

## 所有権移管

source構築込みの測定。移管のみの割当はN32/N4096でArray 40 B、HashSet 104 B、Dictionary 128 B。source構築時間は残る。

| Type | Copy mean ± Error (µs) | Move mean ± Error (µs) | Copy (allocated) | Move (allocated) |
|---|---:|---:|---:|---:|
| Array | 1.692 ± 1.701 | 0.794 ± 0.936 | 32.09 KiB | 16.06 KiB |
| HashSet | 29.125 ± 17.843 | 25.424 ± 2.804 | 152.18 KiB | 76.17 KiB |
| Dictionary | 58.984 ± 8.757 | 23.225 ± 6.975 | 190.23 KiB | 95.20 KiB |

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

### Orderedスナップショット（同一run）

| Implementation | Latest only (B) | All 65 (B) |
|---|---:|---:|
| BCL OrderedDictionary | 97376 | 6324760 |
| ValueOrderedDictionary | 130296 | 8463024 |
| ValueSortedArrayDictionary | 32960 | 2140864 |

[保持メモリの測定データ](../benchmark-retained-50022650896.json)。

## 重点測定（今回の公開候補測定）

Frozenは旧経路の再現、SortedArray/Orderedはコンストラクター再構築との比較であり、旧バイナリとの比較ではない。

| Operation | Reference mean ± Error (µs) | Optimized mean ± Error (µs) | Reference / optimized allocation |
|---|---:|---:|---|
| Hash dictionary interface / native equality | 20.513 ± 1.989 | 18.194 ± 2.779 | 0 / 0 B |
| Frozen dictionary replacement | 393.791 ± 311.084 | 88.197 ± 16.191 | 986892 / 243912 B |
| Sorted array dictionary Build | 206.100 ± 6.887 | 84.302 ± 15.499 | 452978 / 110760 B |
| Ordered dictionary Build | 37.492 ± 2.362 | 11.917 ± 1.652 | 130264 / 130264 B |

Orderedの直接構築は34.978 µs、BCLは17.965 µs（Errorは5.767、1.566 µs）。配列等価比較は32/4096件、既定/modulo-17 comparer、等しい入力/末尾のみ異なる入力を比較。ValueArray/BCLの平均比は1.00〜1.41、全条件で割当0 B。[配列測定](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857442)。

## Builderの契約をそろえた比較

4096件の辞書、16件の既存値変更、Builder生成から最終snapshotまで。ShortRun、同一run内の平均。時間比・割当比は各契約のValueHashDictionaryを1とする。

| 実装・操作 | µs | Error (µs) | B/op | 時間比 | 割当比 |
|---|---:|---:|---:|---:|---:|
| ValueHashDictionary MoveToImmutable | 20.241 | 39.169 | 97562 | 1.00 | 1.00 |
| Badeend Build | 24.620 | 6.415 | 97336 | 1.22 | 1.00 |
| ValueHashDictionary Build | 61.664 | 10.554 | 194837 | 1.00 | 1.00 |
| Badeend ToValueDictionary | 39.469 | 3.419 | 194672 | 0.64 | 1.00 |

永続ValueDictionaryのBuildは2.023 µs（3320 B/op）、MoveToImmutableは2.034 µs（3320 B/op）。平均値の順位は測定誤差を考慮する必要がある。MoveToImmutableはBuilderを空にする一方、Badeend Buildは編集を終了する。 [測定ログ](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857631)

## OrderedとSortedの等価比較

独立した等しい4096件の整数コレクション、同一の順序・等価比較方針。同一runnerのShortRun。Sharedは公開ValueEqualityの検索・列挙経路、Nativeは位置またはソート順の直接比較です。順序Comparerのインスタンスやストレージが異なる場合は共通経路を使用します。

| 型 | Shared 平均 ± Error (µs) | Native 平均 ± Error (µs) | Shared / Native 割当 |
|---|---:|---:|---:|
| Ordered dictionary | 11.878 ± 0.091 | 6.864 ± 0.260 | 0 / 0 B |
| Sorted array dictionary | 180.618 ± 0.940 | 18.114 ± 0.362 | 0 / 0 B |
| Sorted set | 190.686 ± 27.524 | 77.773 ± 1.869 | 64 / 0 B |
| Sorted tree dictionary | 345.306 ± 2.972 | 56.964 ± 3.232 | 56 / 0 B |

ErrorはBenchmarkDotNetの報告する区間の半幅であり、標準偏差ではありません。測定値は正確な高速化率を保証しません。[測定ログ](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857531)。過去のOrdered同一run比較は20.244対9.810 µs、両方割当0 Bでした（[ログ](https://github.com/Immutive/ValueCollections/actions/runs/49792986740/job/153405222989)）。

## Frozen等価比較・最新測定

| Type | Shared (µs) | Native (µs) | Shared / Native time | Shared / Native allocation |
|---|---:|---:|---:|---:|
| FrozenSet | 9.453 | 7.079 | 1.34 | 32 / 0 B |
| FrozenDictionary | 24.020 | 18.243 | 1.32 | 40 / 0 B |

[Set](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857539) · [Dictionary](https://github.com/Immutive/ValueCollections/actions/runs/50022650896/job/154199857631)

## レコードのスナップショット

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

## 再現と出典

測定対象のコミットをcheckoutし、benchmark guideのprofileとフィルターを使用する。現在のコードを測る場合は別の測定として記録する。共有runnerの測定値は性能保証ではない。

- [142-case measurement](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7753030395)
- [#34](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7763990655), [#35](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764321462), [#36](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764530292), [#37](https://github.com/Immutive/ValueCollections/issues/37), [#38](https://github.com/Immutive/ValueCollections/issues/38)
- [Benchmark guide](https://github.com/Immutive/ValueCollections/blob/main/benchmarks/README.md)
