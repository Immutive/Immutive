[English](README.md)

# 電力料金の再計算で何を省けたか

[調査 #478](https://github.com/Immutive/Immutive/issues/478) では、4,096行の検針値から請求額を求めた。単価だけを変えると、次の集計で前の使用量を再利用できた。2行を続けて訂正すると再走査した。

[Program.cs](Program.cs) の `Rows` は通常の `ImmutableList<Reading>`、ValueCollections を使う場合は `ValueList<Reading>`。行は `readonly record struct Reading(int Units)`。通常版と自動版で集計式は共通。

```csharp
static long Total(Rows rows) => rows.Sum(row => (long)row.Units);
```

## 検算

全12方式で同じ512操作を5組ずつ実行した。各操作直後の請求額を、配列を毎回全件集計した結果と照合した。初期合計は40,960。各組で64件を拒否し、最終額は1,516,624 × 5.1 = 7,734,782.4 で一致した。別の説明モード検査では Optimize 単独と5製品併用の両方で `decimal.GetBits` まで一致し、初回を除く内訳も同じだった。

- **再利用192回**。単価変更128回（`with` と `WithPrice` が各64回）と入力拒否64回で、リストが同じ参照のまま残った。価格変更メソッドの中身を解析する必要はなかった。
- **差分288回**。`SetItem` で更新元・先と変更位置を確認し、1行の寄与だけを取り替えた。
- **再走査32回**。2行の編集では直前の1操作だけから前の合計との対応を確認できなかった。採算による通常処理への復帰は0回。金額の乗算は毎回行った。

## 操作当たりの費用

[実測記録](billing.csv) の各組の平均を使い、時間は5組の中央値と範囲、現スレッドの割当は中央値を示す。方式・組ごとに新しいプロセスを起動し、64操作の予熱後に計測した。組ごとに実行順を反転した。入力処理、更新、料金計算と金額照合を含む。初期構築、初回集計、画面描画は含まない。

| 方式 | 中央値 (µs) | 最小–最大 (µs) | B/操作 |
|---|---:|---:|---:|
| 通常 | 110.613 | 94.746–296.664 | 465.50 |
| Optimize 単独 | 8.042 | 6.093–12.640 | 398.00 |
| 手書き | 0.432 | 0.399–6.683 | 393.50 |
| Immutability | 103.588 | 74.533–144.331 | 465.50 |
| Purity | 87.289 | 71.054–119.344 | 465.50 |
| Invariants | 75.508 | 73.816–122.811 | 480.50 |
| StructuralView | 103.256 | 78.021–122.782 | 1953.11 |
| ValueCollections | 103.991 | 74.638–138.178 | 493.00 |
| ValueCollections + Optimize | 7.718 | 4.536–12.527 | 425.50 |
| 5製品 | 106.581 | 90.512–106.990 | 1995.61 |
| 5製品 + Optimize | 15.699 | 7.166–58.095 | 1928.11 |
| 5製品 + 手書き | 4.323 | 2.546–21.713 | 1923.61 |

同じ製品構成で、組ごとに自動版の時間を通常版で割った中央値は、標準リストで6.1%、ValueCollections で7.9%、5製品で14.7%。手書きは更新元と変更行を把握し、2行の場合も両方の差を反映できる。5製品併用で自動版は手書きの2.81倍の時間を要した。各組の比から求めた値で、表の中央値同士の比とは異なる。自動版は1ファイルを生成し、単独で2,408 B、ValueCollections 使用時は2,371 B。いずれもアプリ DLL は2,048 B増えた。

[入力処理](Input.cs) では StructuralView が検針値の入力ごとに新しい下書きを作る。0〜9,999の範囲は Invariants または手書きで確認する。Immutability は行型、Purity は乗算式をビルド時に検査する。Optimize が使ったのはリスト型と更新の関係、安全な整数の読み出し。ほかの4製品の保証を自動で取り込む効果は測っていない。編集と検証の割当は残る。短い合成例で組間のばらつきが大きく、単独製品間の速度差や実画面の応答改善は結論にできない。

## 再現

Linux x64、.NET SDK 10.0.405、Python 3、Release。まず[パッケージのソース](https://github.com/Immutive/Immutive/tree/fdaf59dde527e1edfa5fb2488c9f544e168bd67d37f11a3216338be8c8791f5b/products/Optimize)の `products/Optimize` で実行する。

```sh
dotnet pack src/Immutive.Optimize -c Release -o artifacts/feed
```

[5製品の検証版](https://github.com/Immutive/Immutive/tree/b8801fdad5cbcfb848454f551186fac9c62ecd90864b6202b657bdcd737bf7e7/products)を含むこの調査ブランチの `docs/experiments/optimize-billing` へ移り、ローカルパッケージのパスを指定する。他のビルド・計測と重ねない。

```sh
export DOTNET_PROCESSOR_COUNT=2
python3 run.py /path/to/Immutive.Optimize.0.2.0-beta.1.nupkg --runs 5 > mine.csv
```

[run.py](run.py) は実行時の段階コンパイルを無効にし、参照したパッケージのハッシュと Optimize の生成ファイル数を確認する。同じ版名で別のパッケージを復元済みなら `NUGET_PACKAGES` に新しいディレクトリを指定する。実測版の SHA-256 は `352970f50f27b59247eab83855075b896ac64c614a76762410897607f05bf8f1`。
