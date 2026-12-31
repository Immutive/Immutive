# 定員を超える予約を防ぐ

[English](README.md) · [ライブラリの使い方](../../README.ja.md)

2席のうち1席は予約済みです。次の予約で満席になり、空席表示が0になります。もう1件の予約は `SeatLimit` で拒否され、版は1のまま、コマンドも出ません。1件取り消すと空席が1つ戻ります。

## 実行

この例だけ [Immutive.Invariants 1.5.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.5.0) も使います。Invariants と StateMachines のパッケージを同じフォルダーに置き、`/path/to/packages` をそのパスに置き換えます。StateMachines ディレクトリか StateMachines パッケージの展開先の直下で .NET 10 SDK を使います。

```sh
dotnet restore samples/Constrained --source /path/to/packages
dotnet run -c Release --no-restore --project samples/Constrained
```

```text
Book v1 OK
Free seats 0
Book v1 SeatLimit
Cancel v2 OK
Free seats 1
3 states, 6 steps, Satisfied
Closed counter, capacity Satisfied, service Violated on Book
```

## 受理すべき操作を検査する

[Screening.cs](Screening.cs) で定員の制約を一度だけ定義します。Invariants が初期状態を作る `Create` と、変更案を検査する `TryCreate` を生成します。[Program.cs](Program.cs) の `Handle` と `Explore` は同じ遷移を使います。状態を値で比較できるレコードにしたので、取り消して元に戻ると探索済みの状態だと分かります。

予約数が0、1、2の各状態で `Book` と `Cancel` を調べます。すべての操作を拒否する閉鎖中の窓口でも定員は守れます。`EveryStep` で操作前の空席から受理の可否、変更後の予約数、表示コマンドを検査すると、最初の `Book` が反例になります。この例で管理するのは席数だけで、表示コマンドの内容はコンソールに出力します。
