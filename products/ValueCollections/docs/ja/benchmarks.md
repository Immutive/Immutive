# ベンチマークと競合比較

[English](../en/benchmarks.md) · [計算量仕様](complexity.md) · [旧142ケースCSV](../benchmark-results-49669180104.csv)

[競合比較 CSV](../benchmark-results-bf5b819-competitive.csv) · [bf5b819](https://github.com/Immutive/Immutive/tree/bf5b819b26eab92ff19ff07c4c7292fe88e8c0a49b09df7ff73151f944d26e41/products/ValueCollections)

## 測定条件

2026-12-26、共有 Linux x64、Intel Xeon Platinum 8573C、SDK 10.0.405、.NET 10.0.16、BenchmarkDotNet 0.15.8。4096 件の int、seed 42。検索は64操作を1操作に換算し、辞書と集合のヒット率は50%。一括更新は16回の編集と最終スナップショットの生成。等価比較には同じ内容の別の値を使用。競合は BCL、Badeend.ValueCollections 0.3.2、ImTools.dll 4.0.0、TunnelVisionLabs.Collections.Trees 1.0.0-alpha.74。

再現には製品直下で下記のコマンドを使います。3 種類の比較を独立した作業ディレクトリで並列実行し、各プロセスを別の論理 CPU に固定しました。各ケースは起動1回、準備3回、計測3回です。CSV には表の114件と実装経路や出力契約を変えた11件を収録。125件のうち92件で99.9%信頼区間の半幅が平均を超えました。この共有環境での少数試行から速度の順位を判断することはできません。Lookup と MultiSet は[注文データで別途比較](https://github.com/Immutive/Immutive/tree/bf5b819b26eab92ff19ff07c4c7292fe88e8c0a49b09df7ff73151f944d26e41/examples/BusinessDataManagement)しています。

```sh
python3 benchmarks/run.py smoke
DOTNET_PROCESSOR_COUNT=1 taskset -c 2 python3 benchmarks/run.py measure --profile competitive-dictionary --job short
DOTNET_PROCESSOR_COUNT=1 taskset -c 3 python3 benchmarks/run.py measure --profile competitive-sequence --job short
DOTNET_PROCESSOR_COUNT=1 taskset -c 4 python3 benchmarks/run.py measure --profile competitive-set --job short
DOTNET_PROCESSOR_COUNT=2 python3 benchmarks/run.py retained --profile competitive-dictionary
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
| BCL ImmutableArray | 1814.97 | 4259.46 | 16440 | 0.45 / 0.50 | 0.57 / 13.01 |
| BCL ImmutableList | 1808.23 | 917.82 | 1176 | 0.45 / 0.04 | 0.57 / 0.93 |
| **ValueArray** | 4021.62 | 19764.95 | 32888 | 1.00 / 1.00 | 1.27 / 26.02 |
| **ValueList** | 3170.19 | 3269.77 | 1264 | 0.79 / 0.04 | 1.00 / 1.00 |
| Badeend | 2593.73 | 3311.77 | 16456 | 0.64 / 0.50 | 0.82 / 13.02 |
| Trees | 3537.53 | 18127.17 | 520 | 0.88 / 0.02 | 1.12 / 0.41 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1741.51 | 1461.99 | 16408 | 0.86 / 1.00 | 0.02 / 0.08 |
| BCL ImmutableList | 96496.07 | 189512.31 | 196632 | 47.88 / 11.95 | 1.10 / 1.00 |
| **ValueArray** | 2015.20 | 6675.19 | 16448 | 1.00 / 1.00 | 0.02 / 0.08 |
| **ValueList** | 87421.15 | 101270.08 | 196672 | 43.38 / 11.96 | 1.00 / 1.00 |
| Badeend | 1827.44 | 5444.40 | 16456 | 0.91 / 1.00 | 0.02 / 0.08 |
| Trees | 227670.51 | 1489581.12 | 45776 | 112.98 / 2.78 | 2.60 / 0.23 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 11237.40 | 95193.53 | 0 | 0.98 / — | 0.09 / — |
| BCL ImmutableList | 56324.87 | 144991.67 | 0 | 4.92 / — | 0.47 / — |
| **ValueArray** | 11442.75 | 134594.49 | 0 | 1.00 / — | 0.10 / — |
| **ValueList** | 119058.62 | 737431.28 | 0 | 10.40 / — | 1.00 / — |
| Badeend | 3369.59 | 752.37 | 0 | 0.29 / — | 0.03 / — |
| Trees | 80464.58 | 134720.34 | 0 | 7.03 / — | 0.68 / — |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 415.02 | 1226.86 | 0 | 1.23 / — | <0.01 / — |
| BCL ImmutableList | 485900.57 | 421560.88 | 0 | 1437.63 / — | 3.06 / — |
| **ValueArray** | 337.99 | 289.09 | 0 | 1.00 / — | <0.01 / — |
| **ValueList** | 158741.45 | 112216.59 | 0 | 469.67 / — | 1.00 / — |
| Badeend | 535.67 | 2289.55 | 0 | 1.58 / — | <0.01 / — |
| Trees | 2840353.81 | 10068446.23 | 0 | 8403.71 / — | 17.89 / — |

**インデックス参照（1回当たり）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 0.72 | 2.56 | 0 | 0.83 / — | 0.02 / — |
| BCL ImmutableList | 24.83 | 59.92 | 0 | 28.30 / — | 0.73 / — |
| **ValueArray** | 0.88 | 3.44 | 0 | 1.00 / — | 0.03 / — |
| **ValueList** | 34.24 | 226.22 | 0 | 39.02 / — | 1.00 / — |
| Badeend | 1.71 | 6.36 | 0 | 1.95 / — | 0.05 / — |
| Trees | 351.44 | 2967.62 | 0 | 400.56 / — | 10.26 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueArray = 1 | ValueList = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableArray | 1591.53 | 4958.86 | 16408 | 0.77 / 1.00 | 26.52 / 146.50 |
| BCL ImmutableList | 166.38 | 199.71 | 72 | 0.08 / <0.01 | 2.77 / 0.64 |
| **ValueArray** | 2072.76 | 2852.57 | 16448 | 1.00 / 1.00 | 34.54 / 146.86 |
| **ValueList** | 60.02 | 122.81 | 112 | 0.03 / 0.01 | 1.00 / 1.00 |
| Badeend | 1609.65 | 604.37 | 16456 | 0.78 / 1.00 | 26.82 / 146.93 |
| Trees | 1558.31 | 7999.70 | 464 | 0.75 / 0.03 | 25.96 / 4.14 |

### 集合

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 10974.46 | 11659.68 | 5704 | 1.77 / 0.99 | 0.97 / 0.04 |
| BCL FrozenSet | 162179.43 | 587759.22 | 175304 | 26.08 / 30.31 | 14.32 / 1.12 |
| **ValueSet** | 6217.67 | 7827.66 | 5784 | 1.00 / 1.00 | 0.55 / 0.04 |
| **ValueHashSet** | 11321.82 | 1722.83 | 155880 | 1.82 / 26.95 | 1.00 / 1.00 |
| Badeend | 62555.88 | 170892.78 | 77896 | 10.06 / 13.47 | 5.53 / 0.50 |
| Trees | 30162.57 | 52955.19 | 4808 | 4.85 / 0.83 | 2.66 / 0.03 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 1642484.62 | 1227782.72 | 229456 | 0.50 / 1.00 | 25.37 / 2.94 |
| BCL FrozenSet | 255268.75 | 764573.88 | 175241 | 0.08 / 0.76 | 3.94 / 2.25 |
| **ValueSet** | 3279482.12 | 16634663.61 | 229488 | 1.00 / 1.00 | 50.65 / 2.94 |
| **ValueHashSet** | 64749.58 | 476929.67 | 77936 | 0.02 / 0.34 | 1.00 / 1.00 |
| Badeend | 60080.25 | 356766.37 | 77896 | 0.02 / 0.34 | 0.93 / 1.00 |
| Trees | 6354823.49 | 2256216.91 | 344240 | 1.94 / 1.50 | 98.14 / 4.42 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 165378.48 | 103417.82 | 0 | 0.93 / — | 23.39 / — |
| BCL FrozenSet | 3553.41 | 15912.11 | 0 | 0.02 / — | 0.50 / — |
| **ValueSet** | 176949.05 | 153282.09 | 0 | 1.00 / — | 25.03 / — |
| **ValueHashSet** | 7070.89 | 5346.42 | 0 | 0.04 / — | 1.00 / — |
| Badeend | 8236.76 | 13389.05 | 0 | 0.05 / — | 1.16 / — |
| Trees | 134609.46 | 91912.42 | 0 | 0.76 / — | 19.04 / — |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 1185920.89 | 6152231.67 | 78040 | 0.79 / — | 37.45 / — |
| BCL FrozenSet | 18753.03 | 26536.96 | 0 | 0.01 / — | 0.59 / — |
| **ValueSet** | 1491972.07 | 319344.24 | 0 | 1.00 / — | 47.11 / — |
| **ValueHashSet** | 31670.81 | 101168.60 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 25357.16 | 67726.04 | 0 | 0.02 / — | 0.80 / — |
| Trees | 2359288.87 | 776295.63 | 131752 | 1.58 / — | 74.49 / — |

**集合検索（成功率50%）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 44.92 | 232.01 | 0 | 1.25 / — | 9.84 / — |
| BCL FrozenSet | 4.51 | 3.79 | 0 | 0.13 / — | 0.99 / — |
| **ValueSet** | 36.05 | 47.53 | 0 | 1.00 / — | 7.89 / — |
| **ValueHashSet** | 4.57 | 2.41 | 0 | 0.13 / — | 1.00 / — |
| Badeend | 3.03 | 2.15 | 0 | 0.08 / — | 0.66 / — |
| Trees | 627.08 | 1549.82 | 136 | 17.40 / — | 137.30 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueSet = 1 | ValueHashSet = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableHashSet | 932.63 | 5912.94 | 832 | 1.43 / 0.96 | 0.09 / 0.01 |
| BCL FrozenSet | 187511.40 | 485493.07 | 175248 | 287.90 / 202.83 | 18.16 / 2.25 |
| **ValueSet** | 651.31 | 1856.42 | 864 | 1.00 / 1.00 | 0.06 / 0.01 |
| **ValueHashSet** | 10323.96 | 8468.37 | 77936 | 15.85 / 90.20 | 1.00 / 1.00 |
| Badeend | 46479.12 | 54004.31 | 77896 | 71.36 / 90.16 | 4.50 / 1.00 |
| Trees | 6479.99 | 43461.27 | 856 | 9.95 / 0.99 | 0.63 / 0.01 |

### 辞書

**16件編集＋最終スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 11294.11 | 21413.04 | 3176 | 3.76 / 0.96 | 0.21 / 0.02 |
| BCL FrozenDictionary | 133139.72 | 109808.60 | 243904 | 44.37 / 73.47 | 2.48 / 1.25 |
| **ValueDictionary** | 3000.96 | 607.09 | 3320 | 1.00 / 1.00 | 0.06 / 0.02 |
| **ValueHashDictionary** | 53755.51 | 73383.47 | 194833 | 17.91 / 58.68 | 1.00 / 1.00 |
| Badeend (reusable) | 92658.78 | 248547.34 | 194672 | 30.88 / 58.64 | 1.72 / 1.00 |
| ImTools | 5716.46 | 27512.80 | 5080 | 1.90 / 1.53 | 0.11 / 0.03 |
| Trees | 89723.60 | 478420.98 | 11552 | 29.90 / 3.48 | 1.67 / 0.06 |

**入力からの構築**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1705315.38 | 2331219.99 | 229448 | 0.86 / 1.00 | 10.27 / 2.35 |
| BCL FrozenDictionary | 485279.30 | 2207808.26 | 469186 | 0.24 / 2.04 | 2.92 / 4.82 |
| **ValueDictionary** | 1984805.19 | 2008590.74 | 229480 | 1.00 / 1.00 | 11.95 / 2.36 |
| **ValueHashDictionary** | 166113.46 | 733401.69 | 97432 | 0.08 / 0.42 | 1.00 / 1.00 |
| Badeend | 43633.42 | 117977.31 | 97336 | 0.02 / 0.42 | 0.26 / 1.00 |
| ImTools | 2796099.82 | 9194740.40 | 1359120 | 1.41 / 5.92 | 16.83 / 13.95 |
| Trees | 6793291.19 | 3555010.66 | 390232 | 3.42 / 1.70 | 40.90 / 4.01 |

**全件列挙**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 124533.97 | 108925.47 | 0 | 0.38 / — | 16.57 / — |
| BCL FrozenDictionary | 8086.43 | 21651.77 | 0 | 0.02 / — | 1.08 / — |
| **ValueDictionary** | 330200.12 | 3344894.02 | 0 | 1.00 / — | 43.94 / — |
| **ValueHashDictionary** | 7514.85 | 5718.00 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 7879.38 | 10963.64 | 0 | 0.02 / — | 1.05 / — |
| ImTools | 142607.70 | 55370.87 | 176 | 0.43 / — | 18.98 / — |
| Trees | 116317.38 | 147470.76 | 0 | 0.35 / — | 15.48 / — |

**キー検索（成功率50%）**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 20.97 | 34.62 | 0 | 1.31 / — | 4.67 / — |
| BCL FrozenDictionary | 5.06 | 14.34 | 0 | 0.32 / — | 1.13 / — |
| **ValueDictionary** | 15.99 | 44.43 | 0 | 1.00 / — | 3.56 / — |
| **ValueHashDictionary** | 4.49 | 7.15 | 0 | 0.28 / — | 1.00 / — |
| Badeend | 5.03 | 29.26 | 0 | 0.31 / — | 1.12 / — |
| ImTools | 52.80 | 308.35 | 0 | 3.30 / — | 11.76 / — |
| Trees | 3184.22 | 32959.44 | 136 | 199.09 / — | 708.99 / — |

**1件変更＋スナップショット**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 1244.91 | 2115.16 | 432 | 6.20 / 0.93 | 0.05 / <0.01 |
| BCL FrozenDictionary | 166681.07 | 236359.11 | 243904 | 830.51 / 525.66 | 7.20 / 2.50 |
| **ValueDictionary** | 200.70 | 117.75 | 464 | 1.00 / 1.00 | 0.01 / <0.01 |
| **ValueHashDictionary** | 23164.52 | 76225.19 | 97400 | 115.42 / 209.91 | 1.00 / 1.00 |
| Badeend | 50572.86 | 93806.32 | 97336 | 251.99 / 209.78 | 2.18 / 1.00 |
| ImTools | 147.62 | 350.51 | 200 | 0.74 / 0.43 | 0.01 / <0.01 |
| Trees | 3210.46 | 4065.98 | 1824 | 16.00 / 3.93 | 0.14 / 0.02 |

**独立した同内容の等価比較**

| ライブラリ・実装 | ns/op | Error | B/op | ValueDictionary = 1 | ValueHashDictionary = 1 |
|---|---:|---:|---:|---:|---:|
| BCL ImmutableDictionary | 582633.95 | 1828220.05 | 0 | 1.03 / — | 44.54 / — |
| BCL FrozenDictionary | 11772.38 | 17106.64 | 0 | 0.02 / — | 0.90 / — |
| **ValueDictionary** | 564107.82 | 1740041.98 | 0 | 1.00 / — | 43.12 / — |
| **ValueHashDictionary** | 13081.81 | 3204.89 | 0 | 0.02 / — | 1.00 / — |
| Badeend | 13117.43 | 15292.17 | 0 | 0.02 / — | 1.00 / — |
| ImTools | 371908.18 | 183898.85 | 176 | 0.66 / — | 28.43 / — |
| Trees | 1875766.34 | 1775239.36 | 557056 | 3.33 / — | 143.39 / — |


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

[辞書の保持量の全試行](../benchmark-retained-bf5b819.json)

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
