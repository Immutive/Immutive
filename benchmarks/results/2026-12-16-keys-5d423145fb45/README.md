# 明細 ID に欠番がある場合の比較費用

2026-12-16 UTC ／ [変更前](https://github.com/Immutive/StructuralView/commit/387d13f19448300c1cd486139d55c7a18e226c6371e448a4e49145df1fc1452b) ／ [変更後](https://github.com/Immutive/StructuralView/commit/5d423145fb45b70ffd72bded21487542868d3d201e3b90fc9fab28d3b74bdf8c) ／ [30 条件の集計](summary.tsv) ／ [各組の記録](pairs.tsv)

明細が 1,024 件ある注文で数量と単価から金額を計算し、末尾 1 件だけ金額が変わった明細の ID と新旧金額を一覧にしました。左右ともに ID が 10001、10004、10007 と昇順に並ぶとき、**割り当て量は両ランタイムで約 60% 減りました**。4,096 件では約 68% 減りました。

## 1,024 件の比較

時間は 1 操作あたりの µs、割り当て量は現在のスレッドの 1 操作あたりのバイト数です。矢印は変更前から変更後の値を示します。

| ID の並び | ランタイム | 時間（µs） | 対にした時間比 | 割り当て量（B） |
|---|---|---:|---:|---:|
| 3 ずつ増加 | .NET 10 | 142.04 → 134.03 | 0.953 | 73,944 → 29,560 |
| 3 ずつ増加 | .NET 11 | 172.46 → 158.14 | 0.911 | 73,776 → 29,392 |
| 不規則な欠番 | .NET 10 | 141.15 → 133.71 | 0.957 | 73,944 → 29,560 |
| 不規則な欠番 | .NET 11 | 172.97 → 157.71 | 0.917 | 73,776 → 29,392 |
| 連番 | .NET 10 | 129.64 → 134.62 | 1.028 | 29,560 → 29,560 |
| 連番 | .NET 11 | 160.44 → 159.85 | 0.989 | 29,392 → 29,392 |
| 昇順以外で左右同順 | .NET 10 | 141.78 → 145.06 | 1.032 | 73,944 → 73,944 |
| 昇順以外で左右同順 | .NET 11 | 170.34 → 169.31 | 1.002 | 73,776 → 73,776 |
| 右側が逆順 | .NET 10 | 380.31 → 392.09 | 1.030 | 284,088 → 284,088 |
| 右側が逆順 | .NET 11 | 436.78 → 441.35 | 1.009 | 283,912 → 283,912 |

欠番があり左右とも昇順で同じ ID が並ぶ 12 条件では、時間比が 0.910〜0.957 でした。ほかの 18 条件で割り当て量は同じでしたが、時間比は 0.982〜1.039 で長くなった場合もあります。環境の負荷によるばらつきを含みます。

## どこで費用が変わるか

[キーの検証と検索](../../../src/StructuralView/Engine/Runtime/KeyedIndex.cs)で、既定の照合規則を使う `int` の ID が一つ前より常に大きければ、重複がないと分かります。左右の ID が同じ順に一致すれば、要素の位置を引くための辞書は不要です。

- 連番は先頭との差から位置を求めます。欠番がある場合は、位置の検索が初めて必要になった時点で、取得済みの ID から辞書を一度だけ作ります。入力から ID を読み直しません。
- 昇順が途切れた場合は、そこまでに読んだ ID を含めて辞書で重複を調べます。独自の照合規則では最初からその規則で検査します。
- [検索と重複の検査](../../../tests/StructuralView.EngineRegression/IntegerKeys.cs)と[追加・削除・順序・保存復元の検査](../../../tests/ChangeReuse/SparseKeys.cs)で境界条件を確認できます。

## 再測定

[計測コード](../../StructuralView.Benchmarks/KeyedAmounts.cs)では、数量 2 を 1 に変え、単価を 2 倍にし、元の末尾だけさらに 1 加えます。入力の作成と期待値の検査を終えてから計時します。逆順のケースは変更後の配列を反転し、金額の変更に加えて並べ替えが 1 件あることを確認します。計時中も並べ替えを検出し、金額だけを一覧に収録します。

リポジトリのルートから、現在の版を次の手順で測れます。実行した環境は Linux x64、Intel Xeon Platinum 8573C、SDK 11.0.101、.NET 10.0.16 と 11.0.1 です。Tiered Compilation を無効にし、プロセッサ数を 2 に設定しました。

```sh
export DOTNET_PROCESSOR_COUNT=2
for tfm in net10.0 net11.0
do
  dotnet build benchmarks/StructuralView.Benchmarks -c Release -warnaserror -p:BenchmarkFramework="$tfm"
  dotnet --roll-forward LatestPatch "benchmarks/StructuralView.Benchmarks/bin/Release/$tfm/StructuralView.Benchmarks.dll" --keys
done
```

変更前後を再現する場合は、冒頭の 2 コミットを別々にチェックアウトし、両方の `benchmarks/StructuralView.Benchmarks` に [e1a3e06 の計測用ファイル](https://github.com/Immutive/StructuralView/tree/e1a3e06d554bdcd8b44211eeb718c4d9fbb32793ca2586f02d1fa8952332f2e1/benchmarks/StructuralView.Benchmarks)の `KeyedAmounts.cs` と `Measurements.cs` を適用してビルドします。

- [最初の 6 組](short.tsv)では、約 2 ms を目安に反復回数を決めました。4,096 件の逆順では 1 標本に 1〜2 回しか実行しないことがあり、ばらつきが大きいため、この試行は表の集計から分けました。
- 本測定では Linux の `taskset --cpu-list 2` で実行先の論理 CPU を固定し、[準備後の反復時間](../../StructuralView.Benchmarks/Measurements.cs)を約 20 ms 以上に延ばしました。各条件で 7 標本の中央値を記録し、同じランタイムで変更前後を別プロセスで交互に 12 組、先に実行する側を入れ替えて測りました。
- 時間と割り当て量は各版で 12 回の中央値です。時間比は各組の変更後の時間を変更前の時間で割ってから、12 組の中央値を取ります。表の時間を直接割った値とは異なる場合があります。
