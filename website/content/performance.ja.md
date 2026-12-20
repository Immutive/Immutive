# 性能とメモリ

最初に、変更の有無だけでよいか、1 回で集計するか、結果を後で開くかを決めます。`Compare` の呼び出しだけを測ると、結果を読む時点の処理が計測から漏れます。

## 評価する範囲を選ぶ {#evaluation}

| 目的 | 測る操作 | 停止条件 |
|---|---|---|
| 有無だけを調べる | [`diff.HasChanges`](../api/structurecomparison/#member-haschanges) | 最初の差分か末尾まで。照合用のキーはすべて読んでいる場合がある |
| 一度で集計する | [`schema.VisitChanges`](../api/structureschema-1/#member-visitchanges) | 全件なら最後まで。コールバックで `false` を返すと途中で停止し、走査の戻り値も `false` |
| 後で明細を開く | `diff.Changes` | 列挙したところまで。`ToArray()` なら全件を読み、配列を確保 |
| 別の画面に表示する | [`ForDisplay` と出力](../display/#tables) | それぞれ別に計測。書式や配置の処理が変更検出より重い場合がある |

[点の一覧](../concepts/#inputs)で[変更を数える例](../core/#start)です。メソッド内で次のように呼び出します。

{{code:coreCount}}

**`counter.Total` は 2**、`complete` は `true` です。A を変更し B を削除した場合も 2 件です。削除も含めるため `Modified` と `Structural` の両方を数えます。

<details><summary>クラス内に置く Counter の定義</summary>
{{code:coreVisitor}}
</details>

受け手が構造体なら `ref` を付け、クラスならそのまま渡します。途中で停止したり例外が発生したりしても、それまでの通知は取り消されません。経路を残す場合はコールバック内で [`path.ToPath()`](../api/structurevisitpath/) を呼びます。

1 つの入力なら [`VisitValues`](../api/istructurevaluevisitor/) を使います。子の前に `Enter`、グループの完了後に `Leave` が呼ばれます。`Value<T>` には null を含む単一値が渡されます。[途中終了のテスト]({{github}}/tests/SelectionContracts/ArrayVisits.cs)

## 定義を共有するか、評価結果を共有するか {#memory}

| 共有するもの | 再利用する範囲 |
|---|---|
| 複数の入力で同じスキーマ | 項目と規則。`Read` や `Compare` のたびに評価はやり直す |
| 一覧と詳細で同じ[比較結果](../comparison/#reuse) | 取得済みの値、失敗、変更。前後のツリーは `diff.Before` と `diff.After` を使用 |
| 複数の比較で同じ基準のツリー | 同一のスキーマインスタンスで単独に読んだツリー同士を `CompareTrees` に渡す |

`Select` では対象外の計算を省けますが、キーや条件判定の値は取得する場合があります。同一参照の比較では読み取り自体を省けます。[負荷の大きい中間計算を共有する例]({{github}}/benchmarks/price-sharing.ja.md)

使い終えたら比較、ツリー、表示結果への参照を外します。`Where` や `WhereDisplayValue` では[片側だけでも両方の入力が残ることがあります]({{github}}/tests/ChangeReuse/SnapshotSharing.cs)。大量出力で `WriteHtml` を使うと全体を 1 つの文字列にせずに済みます。表示の中間データやバッファにはメモリが必要です。

## 実測値の読み方と手元での検証 {#measure}

[過去の計測]({{github}}/benchmarks/Competitors/results/2026-12-17T233433Z-52884938f6e1/README.md)では、同じ順序の別々の入力で**キー付きの明細 1,024 件中 103 件の単価**を変更しました。上の 2 行はどちらも件数の取得で、最後の行は全差分の保持です。

| 生成スキーマ、.NET 10.0.16 | 1 回あたりの中央値 | 1 回あたりの割り当て |
|---|---:|---:|
| `VisitChanges` で集計 | 63.61 μs | 13,640 B |
| `Changes.Count()` | 186.83 μs | 107,608 B |
| `Changes.ToArray()` | 189.12 μs | 108,456 B |

Linux x64、AMD EPYC 7763、.NET のプロセッサ数 2、Release ビルド、階層型コンパイル無効、コミット `52884938f6e1`（0.4.0-alpha.1）で測定しました。準備後に 4 プロセスで測った中央値です。割り当ては呼び出しスレッドが対象です。初回起動、保持メモリ、画面の負荷、現在の版の性能は別途測定してください。

[標準の検査]({{github}}/benchmarks/README.ja.md)は別の 512 件の入力を使います。`global.json` の SDK と .NET 10 ランタイムを用意し、リポジトリのルートで実行します。

```sh
dotnet run --project benchmarks/StructuralView.Benchmarks -c Release -- --verify
```

`median_us`、`B/op`、保持バイト数（`live_B`）を分けて比べます。表示は `--display`、不規則な ID や逆順の一覧は `--keys` で試せます。速度を比べる前に ID、変更の種類、件数を照合してください。実際の環境でも変更なし、先頭だけ、末尾だけ、通常の編集を繰り返し測ります。

<!-- editing -->
[Editing](../editing/) ではセッション作成、入力ごとの検証、モデルの再構築を別々に計測します。表示する行を減らしても、下書き全体にまたがる規則の検証範囲は狭まりません。
<!-- /editing -->
