# 性能とメモリ

最初に、変更の有無だけでよいか、1 回で集計するか、結果を後で開くかを決めます。`Compare` の呼び出しだけを測ると、結果を読む時点の処理が計測から漏れます。

## 評価する範囲を選ぶ {#evaluation}

| 知りたいこと | 測る操作 | 処理の範囲 |
|---|---|---|
| 変更があるか | [`HasChanges`](../api/structurecomparison/#member-haschanges) | 最初の差分で停止。照合のためにキーはすべて読んでいる場合がある |
| 何件変わったか | [`VisitChanges`](../api/structureschema-1/#member-visitchanges) | 比較しながら差分を通知。1 つの入力なら `VisitValues` |
| どこがどう変わったか | `diff.Changes.ToArray()` | 最後まで列挙して詳細を保持し、配列を確保。`diff.Before` と `diff.After` を再利用できる |
| 別の画面にどう見せるか | [`ForDisplay` と出力](../display/#tables)を個別に計測 | 書式や配置の処理が変更検出より重い場合がある |

[Core の実行例](../core/#start)では[点の一覧](../concepts/#inputs)で座標の変更を 2 件数えます。A を変更し B を削除した場合も **2 件**です。`Modified` だけを数えると削除が漏れます。集計する型の定義はクラス内に、呼び出しはメソッド内に置きます。

{{code:coreVisitor}}

{{code:coreCount}}

`complete` は `true`、`counter.Total` は **2** です。受け手が構造体なら `ref` を付けて最終状態を受け取り、クラスならそのまま渡します。途中で停止するにはコールバックで `false` を返します。走査の戻り値も `false` になります。後続の処理で例外が発生しても、受け取った通知は取り消されません。[走査中の経路](../api/structurevisitpath/)を後で使うなら、コールバック内で `ToPath()` を呼びます。

[値の走査](../api/istructurevaluevisitor/)では子の前に `Enter`、グループの完了後に `Leave` が呼ばれます。`Value<T>` には null を含む単一値が渡されます。[途中終了のテスト]({{github}}/tests/SelectionContracts/ArrayVisits.cs)

## 必要な結果だけを保持する {#memory}

- 不変の入力を替えて同じスキーマを使えます。`Select` は対象外の計算を省けますが、キーや条件判定の値は取得する場合があります。複数の取得関数で同じデータを使う場合は[負荷の大きい中間計算を共有]({{github}}/benchmarks/price-sharing.ja.md)できます。
- 一覧と詳細で同じ[比較結果](../comparison/#reuse)を使い、取得済みの値や失敗を再利用します。別の `Read` では新たに評価が始まります。同一参照の比較では取得自体を省くことがあります。
- レビューを終えたら比較、ツリー、表示結果への参照を外します。`Where` や `WhereDisplayValue` を使うと片側だけを残しても両方の入力が保持される場合があります。[保持範囲のテスト]({{github}}/tests/ChangeReuse/SnapshotSharing.cs)
- 大量に出力するときは `WriteHtml` などで書き込み先を渡すと、アプリで全体を 1 つの文字列にする処理を省けます。表示の中間データや書き込み先のバッファにはメモリが必要です。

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
