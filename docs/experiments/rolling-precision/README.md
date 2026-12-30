# 移動統計の精度と計算費用

[#546](https://github.com/Immutive/Immutive/issues/546) の倍精度版と整数版を、[#534 の条件](https://github.com/Immutive/Immutive/blob/9375ae0aa0d1b1cc56bb92cb678229e492d0f8b801edfb642dccf255a0c837a5/docs/experiments/rolling-numerics/Protocol.md)で追試した。[実用OSSの試験](../rolling-oss/README.md)とは件数も計測区間も分けた。

## 何が変わったか

- [初回実装](https://github.com/Immutive/Immutive/tree/4e0efcb5a34523be6774cbecd6e39685b5945b1c07e0c2cf61a15ac43d4213a3/products/RollingStatistics)は #534 の整数版に残った二重丸めを解消した。1,049,212,531、−1,506,121,583、−1,590,866,245 の標本分散は、分子を先に double に変換すると 2.2511550058992197 × 10¹⁸ になる。整数比から丸めると 2.2511550058992195 × 10¹⁸。製品の LargeIntegerVarianceIsRoundedOnlyAfterDivision でこの1 ULP差を検査する。
- [改善版](https://github.com/Immutive/Immutive/tree/67b84abea0ad4756375d175332504eedf4e469f46406c509b0a2f8c0b651a2d7/products/RollingStatistics)は倍精度窓で和の二乗を引く際に、桁上がりを64ビットに収める。上限を証明できる積と借りに限ってオーバーフロー検査を省いた。境界の根拠、JIT での呼び出し、[スタックの追試](stack/reproduce.ja.md)も参照。
- どちらも公開済み配布物とは区別する。最初に計測したパッケージは製品をコミットする前の作業版で、[初回](first/package.sha256)と[改善後](measured/package.sha256)のハッシュを分けて記録した。初回の製品ソースは上の初回実装と同一。アセンブリのリポジトリ情報や ZIP に含まれる時刻が変わっても、新しい出力を同じ基準で再検査できる。

## 独立基準と再現性

[通常系列](measured/cases.csv)と[追加の極端な系列](measured/stress.csv)は初回の同名 CSV と一致した。Python で入力を正確な二進有理数として扱い、平均と標本分散を丸めた結果まで比べた。

| 入力 | 通常 | 追加 | 最大 ULP 差 | 特殊値の不一致 |
|---|---:|---:|---:|---:|
| 倍精度 | 24,914 | 223,273 | 0 | 0 |
| int | 1,029 | 145,416 | 0 | 0 |

幅1、整数版の実数入力は契約対象外。CSV の missing はこの除外で、対象系列の出力欠落は合格にしない。ゼロの符号と NaN のペイロードを同一視する。0 ULP は最も近い表現可能値との一致を示す。数学上の値への絶対・相対誤差は個々の列に記載した。

- .NET 10.0.16、Linux x64 の Intel Xeon Platinum 8573C でハードウェア組み込み関数の有効時と無効時の全出力がバイト一致。通常系列の SHA-256 は `9bf60b2eb5f25ac4b0a7c2f17c018b4177b5f8038c9f84adfe975c26dfed6d63`、追加系列は `d09cd03e85a66a30b3ce500340e9a7f31a565f803e47e22adcea4df6a4cd0b86`。
- 別に [RoundingTests](https://github.com/Immutive/Immutive/blob/67b84abea0ad4756375d175332504eedf4e469f46406c509b0a2f8c0b651a2d7/products/RollingStatistics/tests/Contracts/RoundingTests.cs) で中点と隣接値、非正規化数、最大有限値、両符号、相殺、特殊値の退場を確認した。全窓を BigInteger で再計算する検査などの13,903出力を、件数と4統計の順にリトルエンディアンで記録し、NaN とゼロを正規化した。上の TSV 集計とは独立。
- 同一ソースからのビルドで、手元の Intel、[Linux の AMD EPYC 9V45](https://github.com/Immutive/Immutive/actions/runs/52840868090/job/163574015267)、[Windows の AMD EPYC 9V74](https://github.com/Immutive/Immutive/actions/runs/52840868090/job/163574015389) はすべて .NET 10.0.16 x64 で `125F46911902D7EABEB7AA44F5E7ED525F38B12EE574493CC92AF3DDF3F0B5F7` に一致。各パッケージのバイト列は OS とビルドで異なる。
- OrderTests は別々の窓を並列度上限1と2で実行する。先行入力を追い出し、17件を回転・逆順にして最終窓が同じ組合せになった34通りで両版を比較した。途中で窓の内容が違うときの一致や、同じ可変窓への並行書込みは対象外。ARM、任意の将来の JIT、異なる型変換、一般の並列リダクションについては結論を出さない。

## 時間・割当・保持

Linux x64 の同じ共有機、CPU 1 に固定、.NET 10.0.16、Release、階層コンパイル無効。幅16、512、4,096では16,384回、幅65,536では65,536回を1区間として4巡し、各区間の平均の中央値を比較した。p99 は別区間の各巡の99パーセンタイルの中央値。最大は全巡の観測最大。定常割当は一括区間、初期割当は試験用のデリゲートを含む。保持は複数個を満たして GC 後の差を個数で割った概算。

| 版と条件 | 幅512 | 幅4,096 |
|---|---:|---:|
| [初回](first/summary.csv)の広い指数範囲 | 14.73 µs | 11.37 µs |
| [並行ビルド中の変更前](paired/a.csv) | 20.79 µs | 17.73 µs |
| [同上、桁上がり変更の試作](paired/b.csv) | 8.36 µs | 10.24 µs |
| [改善版](measured/summary.csv)の広い指数範囲 | 5.41 µs | 5.19 µs |
| [改善版](measured/summary.csv)の整数版、変動入力 | 0.090 µs | 0.159 µs |

初回と試作では他の製品を含むビルドが並行していた。改善版では別コアで単体検査を実行した。目標は幅512と4,096で各系列の平均の中央値が10 µs以内、定常0 B、初期12W + 8,192 B以下。改善版はすべての対象系列で達成し、初期割当は倍精度7,024 / 42,864 B、整数2,784 / 20,704 B。計測区間だけで最大58 msを超える単発の遅延があった。負荷下の一律の速度や締切は保証できない。

単独実行の対照と改善版は同じ計測プログラムで AB、BA、AB、BA の順に測った。[変更前](quiet/a.csv)と[改善版](quiet/b.csv)の広い指数範囲で、幅512が8.70 → 3.67 µs、幅4,096が9.50 → 3.27 µs。一方、幅512の単調増加は0.598 → 0.630 µs。小差は測定変動と区別できない。この試験中に別のビルドは走らせていないが、専有サーバーでの保証はない。

各更新で極値を調べるのは最大16入力と木の最大12段。倍精度の作業用桁は34語と68語に制限され、桁の積の個数は最大34²。窓幅に比例する再走査はない。保持領域は窓幅に比例する。作業用 stackalloc は倍精度816 B、整数の大きい分子で16 B。Linux x64 で JIT が作るフレームの同時使用の推定値は、.NET 10.0.16 で倍精度1,264 B、整数304 B、11.0.1 で1,376 B と432 B。呼出元や CLR 内部、例外経路は含まず、必要なスレッドスタックの保証値にはできない。借りと桁上がりの境界は各ランタイムで14,280件が多倍長基準と一致した。

## 使用手順

.NET 10.0.405 で製品を pack し、Linux x64 の Bash、Python 3.11、unzip、taskset と .NET SDK 11.0.101 で試験を実施した。履歴に #534 の研究ブランチを含むクローンでこの資料のディレクトリから実行する。run.sh は固定コミットから取り出した自作の入力、基準、計測ループを作業先に置き、[変換](adapt.py)で製品の公開APIにつなぐ。初回コードで時間条件を外すと CSV を残して終了コードが非ゼロになる。

```bash
work=$(mktemp -d)
taskset -c 1 bash run.sh "$first" "$work/first"
taskset -c 1 bash run.sh "$candidate" "$work/current"
taskset -c 1 bash paired.sh "$work/first" "$candidate" "$work/quiet"
taskset -c 2 bash stack/run.sh "$candidate"
taskset -c 3 bash history/run.sh "$candidate" "$valuecollections"
```

`first`、`candidate` はそれぞれの nupkg のパス。`valuecollections` は [1.1.2](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.1.2) の nupkg のパス。[履歴の例](history/Program.cs)は任意の併用を試す。統計パッケージには外部依存を追加しない。整数と倍精度、幅3と5で80版を保存し、全スロット上書き後に復元した統計と、復元後の続き480件を照合した。結果を捨てる SetItem と ToValueList は両型でそれぞれ VC002 と VC003。初期化子の暗黙の Add は [#547](https://github.com/Immutive/Immutive/issues/547) の別変更で、1.1.2 に含まれない。
