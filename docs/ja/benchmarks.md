# ベンチマークと競合比較

[English](../en/benchmarks.md) · [計算量仕様](complexity.md) · [旧142ケースCSV](../benchmark-results-49669180104.csv)

[最新競合CSV](../benchmark-results-49803664070-competitive.csv) · [CI](https://github.com/Immutive/ValueCollections/actions/runs/49803664070)

## 測定条件

2026-12-16の開発時測定。基準run 49803664070、製品コード main dc3e1e09、.NET 10.0.16、SDK 10.0.405、BenchmarkDotNet 0.15.8、Linux x64。競合はBCL、Badeend.ValueCollections 0.3.2、ImTools.dll 4.0.0、TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74。ShortRunはlaunch 1、warmup 3、measurement 3。Errorは99.9%信頼区間の半幅。runner CPU：sequence・array equalityはAMD EPYC 7763、set・dictionaryはAMD EPYC 9V74、orderedはAMD EPYC 9V45、ownershipはIntel Xeon Platinum 8573C。4096件のint、seed42、検索は64操作を1操作へ換算（辞書・集合のhit率50%）。バッチは16編集と最終snapshot生成、等価比較は独立した同内容の比較。BCLの参照等価性とは比較しない。異なるCPU間の倍率は算出しない。競合比較表は最新候補の再測定。測定対象のmerge commitは[a2887ae6](https://github.com/Immutive/ValueCollections/commit/a2887ae6a7b994ed9efa26b12afca67f7dd4abfd59e91858b4a0941afe9157e9)。製品・ベンチマーク入力はmain dc3e1e09と同一。

## 利用上の判断

頻繁な更新と多世代保持には永続型、読み取り中心にはHash/Frozen、連続データにはArrayを候補とする。ValueArrayの等価比較はBCL Spanに近いがBadeendの平均が小さい。競合が速い操作もあり、全面的な優位性は主張しない。BuilderのBuildは再編集可能だが競合の終端Buildとは契約が異なる。Moveは排他的所有権が必要（外部UnsafeMoveFrom）。

## 操作別の競合比較（114ケース）

各操作でValueCollectionsの2種類の内部表現をそれぞれ1.00とする。比率は「対象÷基準」で、小さいほど低コスト。各比率欄は実行時間比 / 割当比。基準割当が0なら — とし、実測B/opで比較する。時間の単位はns/op、Errorは99.9%信頼区間の半幅。太字は基準実装。異なる操作やCPUの倍率は比較しない。

辞書のバッチはBadeendの再利用可能な出力を比較する。シーケンス・集合のバッチはBadeendの終端出力を使用するため、Builderのライフサイクルは同一ではない。

<!-- competitive:start -->

### シーケンス

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 896.90 | 689.12 | 16440 | 0.46 / 0.50 | 0.84 / 13.01 |
| BCL ImmutableList | 989.94 | 75.24 | 1176 | 0.50 / 0.04 | 0.93 / 0.93 |
| **ValueArray** | 1964.87 | 4102.40 | 32888 | 1.00 / 1.00 | 1.85 / 26.02 |
| **ValueList** | 1061.45 | 35.01 | 1264 | 0.54 / 0.04 | 1.00 / 1.00 |
| Badeend | 938.07 | 1094.82 | 16456 | 0.48 / 0.50 | 0.88 / 13.02 |
| Trees | 1884.53 | 633.13 | 520 | 0.96 / 0.02 | 1.78 / 0.41 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 757.30 | 113.52 | 16408 | 0.88 / 1.00 | 0.02 / 0.08 |
| BCL ImmutableList | 50194.02 | 2290.45 | 196632 | 58.29 / 11.95 | 1.07 / 1.00 |
| **ValueArray** | 861.17 | 160.45 | 16448 | 1.00 / 1.00 | 0.02 / 0.08 |
| **ValueList** | 47099.67 | 7449.09 | 196672 | 54.69 / 11.96 | 1.00 / 1.00 |
| Badeend | 847.60 | 310.40 | 16456 | 0.98 / 1.00 | 0.02 / 0.08 |
| Trees | 120501.03 | 15311.75 | 45776 | 139.93 / 2.78 | 2.56 / 0.23 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1394.30 | 245.45 | 0 | 1.01 / — | 0.04 / — |
| BCL ImmutableList | 34769.81 | 1645.94 | 0 | 25.19 / — | 1.01 / — |
| **ValueArray** | 1380.12 | 27.91 | 0 | 1.00 / — | 0.04 / — |
| **ValueList** | 34437.04 | 1444.32 | 0 | 24.95 / — | 1.00 / — |
| Badeend | 1718.36 | 267.81 | 0 | 1.25 / — | 0.05 / — |
| Trees | 47735.95 | 765.55 | 0 | 34.59 / — | 1.39 / — |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 330.55 | 98.43 | 0 | 0.98 / — | <0.01 / — |
| BCL ImmutableList | 252808.59 | 10710.91 | 0 | 746.61 / — | 2.47 / — |
| **ValueArray** | 338.61 | 4.83 | 0 | 1.00 / — | <0.01 / — |
| **ValueList** | 102169.26 | 16417.63 | 0 | 301.73 / — | 1.00 / — |
| Badeend | 336.18 | 19.34 | 0 | 0.99 / — | <0.01 / — |
| Trees | 667474.10 | 71821.78 | 0 | 1971.22 / — | 6.53 / — |

**インデックス参照（1回当たり）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 0.64 | 0.40 | 0 | 1.02 / — | 0.06 / — |
| BCL ImmutableList | 11.10 | 1.13 | 0 | 17.77 / — | 0.97 / — |
| **ValueArray** | 0.62 | 0.06 | 0 | 1.00 / — | 0.05 / — |
| **ValueList** | 11.50 | 0.11 | 0 | 18.41 / — | 1.00 / — |
| Badeend | 0.85 | 0.02 | 0 | 1.37 / — | 0.07 / — |
| Trees | 71.28 | 6.48 | 0 | 114.13 / — | 6.20 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 754.53 | 292.65 | 16408 | 0.85 / 1.00 | 23.99 / 146.50 |
| BCL ImmutableList | 22.24 | 4.67 | 72 | 0.03 / <0.01 | 0.71 / 0.64 |
| **ValueArray** | 886.73 | 379.20 | 16448 | 1.00 / 1.00 | 28.20 / 146.86 |
| **ValueList** | 31.45 | 19.29 | 112 | 0.04 / 0.01 | 1.00 / 1.00 |
| Badeend | 946.38 | 748.64 | 16456 | 1.07 / 1.00 | 30.09 / 146.93 |
| Trees | 688.85 | 69.29 | 464 | 0.78 / 0.03 | 21.90 / 4.14 |

### 集合

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 3323.24 | 712.41 | 5704 | 0.99 / 0.99 | 0.43 / 0.04 |
| BCL FrozenSet | 56652.20 | 1544.34 | 175304 | 16.95 / 30.31 | 7.36 / 1.12 |
| **ValueSet** | 3343.09 | 357.08 | 5784 | 1.00 / 1.00 | 0.43 / 0.04 |
| **ValueHashSet** | 7694.94 | 2221.16 | 155880 | 2.30 / 26.95 | 1.00 / 1.00 |
| Badeend | 14863.46 | 1906.31 | 77896 | 4.45 / 13.47 | 1.93 / 0.50 |
| Trees | 12093.09 | 456.04 | 4776 | 3.62 / 0.83 | 1.57 / 0.03 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 754093.96 | 28167.82 | 229456 | 0.99 / 1.00 | 41.23 / 2.94 |
| BCL FrozenSet | 54473.46 | 12717.00 | 175208 | 0.07 / 0.76 | 2.98 / 2.25 |
| **ValueSet** | 764310.09 | 21322.07 | 229488 | 1.00 / 1.00 | 41.78 / 2.94 |
| **ValueHashSet** | 18291.83 | 4021.98 | 77936 | 0.02 / 0.34 | 1.00 / 1.00 |
| Badeend | 12386.04 | 4117.54 | 77896 | 0.02 / 0.34 | 0.68 / 1.00 |
| Trees | 3071272.11 | 397475.93 | 344240 | 4.02 / 1.50 | 167.90 / 4.42 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 54616.39 | 1657.01 | 0 | 1.03 / — | 18.96 / — |
| BCL FrozenSet | 1132.08 | 118.86 | 0 | 0.02 / — | 0.39 / — |
| **ValueSet** | 52905.40 | 1047.27 | 0 | 1.00 / — | 18.37 / — |
| **ValueHashSet** | 2880.02 | 205.85 | 0 | 0.05 / — | 1.00 / — |
| Badeend | 3402.35 | 114.30 | 0 | 0.06 / — | 1.18 / — |
| Trees | 60795.04 | 5603.93 | 0 | 1.15 / — | 21.11 / — |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 265839.35 | 17705.11 | 78040 | 1.80 / — | 18.79 / — |
| BCL FrozenSet | 8417.62 | 109.18 | 0 | 0.06 / — | 0.60 / — |
| **ValueSet** | 147681.01 | 20293.19 | 0 | 1.00 / — | 10.44 / — |
| **ValueHashSet** | 14145.74 | 1845.46 | 0 | 0.10 / — | 1.00 / — |
| Badeend | 9843.33 | 715.75 | 0 | 0.07 / — | 0.70 / — |
| Trees | 1556955.60 | 73638.57 | 131752 | 10.54 / — | 110.07 / — |

**集合検索（成功率50%）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 13.22 | 0.46 | 0 | 0.94 / — | 4.82 / — |
| BCL FrozenSet | 2.08 | 0.06 | 0 | 0.15 / — | 0.76 / — |
| **ValueSet** | 14.11 | 4.35 | 0 | 1.00 / — | 5.15 / — |
| **ValueHashSet** | 2.74 | 0.36 | 0 | 0.19 / — | 1.00 / — |
| Badeend | 1.83 | 0.41 | 0 | 0.13 / — | 0.67 / — |
| Trees | 274.79 | 12.80 | 136 | 19.48 / — | 100.29 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 249.01 | 25.80 | 832 | 0.98 / 0.96 | 0.07 / 0.01 |
| BCL FrozenSet | 57259.78 | 11756.32 | 175248 | 225.56 / 202.83 | 16.33 / 2.25 |
| **ValueSet** | 253.85 | 40.38 | 864 | 1.00 / 1.00 | 0.07 / 0.01 |
| **ValueHashSet** | 3507.10 | 2543.33 | 77936 | 13.82 / 90.20 | 1.00 / 1.00 |
| Badeend | 14734.94 | 1781.66 | 77896 | 58.05 / 90.16 | 4.20 / 1.00 |
| Trees | 1024.99 | 89.25 | 824 | 4.04 / 0.95 | 0.29 / 0.01 |

### 辞書

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 2380.26 | 274.40 | 3176 | 0.94 / 0.96 | 0.07 / 0.02 |
| BCL FrozenDictionary | 99189.39 | 3146.21 | 243904 | 39.16 / 73.47 | 3.09 / 1.25 |
| **ValueDictionary** | 2533.15 | 164.43 | 3320 | 1.00 / 1.00 | 0.08 / 0.02 |
| **ValueHashDictionary** | 32079.64 | 7800.34 | 194837 | 12.66 / 58.69 | 1.00 / 1.00 |
| Badeend (reusable) | 38091.36 | 2644.14 | 194672 | 15.04 / 58.64 | 1.19 / 1.00 |
| ImTools | 2584.77 | 178.22 | 5080 | 1.02 / 1.53 | 0.08 / 0.03 |
| Trees | 39257.68 | 847.42 | 11552 | 15.50 / 3.48 | 1.22 / 0.06 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1143324.30 | 146546.45 | 229448 | 0.98 / 1.00 | 35.32 / 2.36 |
| BCL FrozenDictionary | 214231.48 | 27576.42 | 469186 | 0.18 / 2.04 | 6.62 / 4.82 |
| **ValueDictionary** | 1167382.41 | 112004.16 | 229480 | 1.00 / 1.00 | 36.06 / 2.36 |
| **ValueHashDictionary** | 32374.08 | 12535.30 | 97400 | 0.03 / 0.42 | 1.00 / 1.00 |
| Badeend | 19280.67 | 1328.99 | 97336 | 0.02 / 0.42 | 0.60 / 1.00 |
| ImTools | 1388675.27 | 199351.78 | 1359120 | 1.19 / 5.92 | 42.89 / 13.95 |
| Trees | 4641886.91 | 322723.87 | 390232 | 3.98 / 1.70 | 143.38 / 4.01 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 116143.14 | 3031.80 | 0 | 1.22 / — | 31.56 / — |
| BCL FrozenDictionary | 7138.42 | 2614.60 | 0 | 0.07 / — | 1.94 / — |
| **ValueDictionary** | 95213.90 | 1587.33 | 0 | 1.00 / — | 25.88 / — |
| **ValueHashDictionary** | 3679.72 | 46.01 | 0 | 0.04 / — | 1.00 / — |
| Badeend | 4729.86 | 107.13 | 0 | 0.05 / — | 1.29 / — |
| ImTools | 73875.25 | 5032.26 | 176 | 0.78 / — | 20.08 / — |
| Trees | 82556.12 | 7432.59 | 0 | 0.87 / — | 22.44 / — |

**キー検索（成功率50%）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 14.09 | 2.80 | 0 | 0.91 / — | 3.77 / — |
| BCL FrozenDictionary | 3.42 | 0.24 | 0 | 0.22 / — | 0.92 / — |
| **ValueDictionary** | 15.50 | 0.23 | 0 | 1.00 / — | 4.15 / — |
| **ValueHashDictionary** | 3.73 | 0.31 | 0 | 0.24 / — | 1.00 / — |
| Badeend | 2.71 | 0.05 | 0 | 0.17 / — | 0.73 / — |
| ImTools | 28.98 | 2.21 | 0 | 1.87 / — | 7.76 / — |
| Trees | 466.44 | 87.19 | 136 | 30.10 / — | 124.92 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 227.32 | 7.36 | 432 | 0.89 / 0.93 | 0.01 / <0.01 |
| BCL FrozenDictionary | 97144.32 | 21560.87 | 243904 | 381.75 / 525.66 | 6.17 / 2.50 |
| **ValueDictionary** | 254.47 | 27.58 | 464 | 1.00 / 1.00 | 0.02 / <0.01 |
| **ValueHashDictionary** | 15743.53 | 4069.71 | 97400 | 61.87 / 209.91 | 1.00 / 1.00 |
| Badeend | 22274.85 | 2202.48 | 97336 | 87.53 / 209.78 | 1.41 / 1.00 |
| ImTools | 79.61 | 13.71 | 200 | 0.31 / 0.43 | 0.01 / <0.01 |
| Trees | 3454.62 | 181.68 | 1824 | 13.58 / 3.93 | 0.22 / 0.02 |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 158070.00 | 3901.00 | 0 | 0.98 / — | 7.30 / — |
| BCL FrozenDictionary | 18190.00 | 1601.00 | 0 | 0.11 / — | 0.84 / — |
| **ValueDictionary** | 160760.00 | 16577.00 | 0 | 1.00 / — | 7.42 / — |
| **ValueHashDictionary** | 21660.00 | 1352.00 | 0 | 0.13 / — | 1.00 / — |
| Badeend | 15680.00 | 387.00 | 0 | 0.10 / — | 0.72 / — |
| ImTools | 290870.00 | 22489.00 | 176 | 1.81 / — | 13.43 / — |
| Trees | 2268280.00 | 239500.00 | 557056 | 14.11 / — | 104.72 / — |

<!-- competitive:end -->

## 所有権移管

source構築込みの測定。移管のみの割当はN32/N4096でArray 40 B、HashSet 104 B、Dictionary 128 B。source構築時間は残る。

| Type | Copy mean ± Error (µs) | Move mean ± Error (µs) | Copy (allocated) | Move (allocated) |
|---|---:|---:|---:|---:|
| Array | 2.799 ± 7.446 | 1.481 ± 6.513 | 32.09 KB | 16.06 KB |
| HashSet | 27.640 ± 29.397 | 20.302 ± 3.716 | 152.18 KB | 76.17 KB |
| Dictionary | 63.051 ± 38.873 | 24.959 ± 8.179 | 190.23 KB | 95.20 KB |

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

[保持メモリの測定データ](../benchmark-retained-49803664070.json)。

## 重点測定（今回の公開候補測定）

Frozenは旧経路の再現、SortedArray/Orderedはコンストラクター再構築との比較であり、旧バイナリとの比較ではない。

| Operation | Reference mean ± Error (µs) | Optimized mean ± Error (µs) | Reference / optimized allocation |
|---|---:|---:|---|
| Hash dictionary interface / native equality | 23.550 ± 2.697 | 21.660 ± 1.352 | 0 / 0 B |
| Frozen dictionary replacement | 425.683 ± 97.296 | 87.126 ± 28.918 | 986892 / 243912 B |
| Sorted array dictionary Build | 179.453 ± 73.643 | 67.781 ± 10.943 | 442.36 / 108.16 KB |
| Ordered dictionary Build | 25.395 ± 7.194 | 7.889 ± 5.514 | 127.21 / 127.21 KB |

Orderedの直接構築は26.83 µs、BCLは13.43 µs（Errorは9.025、3.084 µs）。配列等価比較は32/4096件、既定/modulo-17 comparer、等しい入力/末尾のみ異なる入力を比較。ValueArray/BCLの平均比は1.01〜1.14、全条件で割当0 B。[配列測定](https://github.com/Immutive/ValueCollections/actions/runs/49803664070/job/153442120783)。

## Builderの契約をそろえた比較

4096件の辞書、16件の既存値変更、Builder生成から最終snapshotまで。ShortRun、同一run内の平均。時間比・割当比は各契約のValueHashDictionaryを1とする。

| 実装・操作 | µs | Error (µs) | B/op | 時間比 | 割当比 |
|---|---:|---:|---:|---:|---:|
| ValueHashDictionary MoveToImmutable | 15.975 | 1.552 | 97562 | 1.00 | 1.00 |
| Badeend Build | 22.333 | 4.673 | 97336 | 1.40 | 1.00 |
| ValueHashDictionary Build | 32.080 | 7.800 | 194837 | 1.00 | 1.00 |
| Badeend ToValueDictionary | 38.091 | 2.644 | 194672 | 1.19 | 1.00 |

永続ValueDictionaryのBuildは2.533 µs、MoveToImmutableは2.403 µs、両方3320 B/op。平均値の順位は測定誤差を考慮する必要がある。MoveToImmutableはBuilderを空にする一方、Badeend Buildは編集を終了する。 [測定ログ](https://github.com/Immutive/ValueCollections/actions/runs/49803664070/job/153442120894)

## OrderedとSortedの等価比較

独立した等しい4096件の整数コレクション、同一の順序・等価比較方針。同一runnerのShortRun。Sharedは公開ValueEqualityの検索・列挙経路、Nativeは位置またはソート順の直接比較です。順序Comparerのインスタンスやストレージが異なる場合は共通経路を使用します。

| 型 | Shared 平均 ± Error (µs) | Native 平均 ± Error (µs) | Shared / Native 割当 |
|---|---:|---:|---:|
| Ordered dictionary | 10.748 ± 2.301 | 4.711 ± 1.632 | 0 / 0 B |
| Sorted array dictionary | 113.60 ± 30.85 | 13.06 ± 16.35 | 0 / 0 B |
| Sorted set | 128.03 ± 187.261 | 63.54 ± 5.448 | 64 / 0 B |
| Sorted tree dictionary | 292.44 ± 52.27 | 47.88 ± 14.14 | 56 / 0 B |

ErrorはBenchmarkDotNetの報告する区間の半幅であり、標準偏差ではありません。Sortedの共通経路の区間は広く、アルゴリズム改善を支持する測定結果ですが正確な高速化率を保証しません。[測定ログ](https://github.com/Immutive/ValueCollections/actions/runs/49803664070/job/153442120613)。過去のOrdered同一run比較は20.244対9.810 µs、両方割当0 Bでした（[ログ](https://github.com/Immutive/ValueCollections/actions/runs/49792986740/job/153405222989)）。

## Frozen等価比較・最新測定

| Type | Shared (µs) | Native (µs) | Shared / Native time | Shared / Native allocation |
|---|---:|---:|---:|---:|
| FrozenSet | 11.820 | 8.545 | 1.38 | 32 / 0 B |
| FrozenDictionary | 25.61 | 21.06 | 1.22 | 40 / 0 B |

[Set](https://github.com/Immutive/ValueCollections/actions/runs/49803664070/job/153442120667) · [Dictionary](https://github.com/Immutive/ValueCollections/actions/runs/49803664070/job/153442120894)

## 再現と出典

測定対象のコミットをcheckoutし、benchmark guideのprofileとフィルターを使用する。現在のコードを測る場合は別の測定として記録する。共有runnerの測定値は性能保証ではない。

- [142-case measurement](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7753030395)
- [#34](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7763990655), [#35](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764321462), [#36](https://github.com/Immutive/ValueCollections/issues/14#issuecomment-7764530292), [#37](https://github.com/Immutive/ValueCollections/issues/37), [#38](https://github.com/Immutive/ValueCollections/issues/38)
- [Benchmark guide](https://github.com/Immutive/ValueCollections/blob/main/benchmarks/README.md)
