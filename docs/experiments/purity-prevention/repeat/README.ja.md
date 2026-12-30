# 実際のソース全体で繰り返したときの負荷

固定した4製品のソースを使い、全体に PureByDefault を指定した。生成済みの同じ Compilation を使い、各回で新しく解析を依頼した。表は Roslyn の WithAnalyzers から GetAnalyzerDiagnosticsAsync が戻るまでの時間、プロセス全体の CPU と .NET の割り当て量。測定範囲は対象製品の診断全体で、通常メソッド以外も含む。DLL 読み込み、生成、コンパイラのエラー確認と結果の文字列比較は除外した。ビルド所要時間や IDE の応答時間は別の指標。

製品ごとに両版を一度ずつ実行後、先頭の版を rc.3、rc.2、rc.2、rc.3 にした4組を測定した。各組で同じ版の診断、位置、件数が初回と一致することを確認した。中央値と各組の比の中央値は別計算。プロセス内の並行処理、JIT や GC の影響を含む。個別値は [data.csv](data.csv)。

| 製品 | 指標 | rc.2 | rc.3 | 変化 |
|---|---|---:|---:|---:|
| Immutive.Invariants | 経過 ms | 125.97 | 133.12 | +7.9% |
| Immutive.Invariants | CPU ms | 363.20 | 430.23 | +23.1% |
| Immutive.Invariants | 割り当て MiB | 2.03 | 2.35 | +16.5% |
| StructuralView | 経過 ms | 7825.59 | 12466.96 | +59.6% |
| StructuralView | CPU ms | 28540.23 | 46252.50 | +62.1% |
| StructuralView | 割り当て MiB | 156.47 | 229.34 | +45.2% |
| Immutive.ValueCollections | 経過 ms | 2042.87 | 2466.96 | +20.1% |
| Immutive.ValueCollections | CPU ms | 7632.10 | 9600.54 | +26.2% |
| Immutive.ValueCollections | 割り当て MiB | 51.82 | 62.13 | +20.0% |
| Immutive.Immutability | 経過 ms | 254.83 | 303.40 | +13.3% |
| Immutive.Immutability | CPU ms | 704.57 | 826.43 | +22.7% |
| Immutive.Immutability | 割り当て MiB | 3.33 | 3.96 | +19.0% |
| 4製品の同じ回の合計 | 経過 ms | 10690.29 | 15279.89 | +42.9% |
| 4製品の同じ回の合計 | CPU ms | 38131.02 | 56875.03 | +49.2% |
| 4製品の同じ回の合計 | 割り当て MiB | 213.60 | 298.18 | +38.8% |
