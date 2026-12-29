# Immutive.StateMachines

[English](README.md) · .NET 10 · 0.1.0-alpha.1 · ローカル試用版

入力を受けて、不変な値を更新するか、理由を返して元の値を保つかを普通の C# で定義できます。

## 上限を超えたら直前の値を保つ

0〜3 のカウンターに 1、1、0、−1 を順に渡します。2回目は上限を超え、3回目は入力そのものが無効です。どちらの後も値は 3 のままです。

```csharp
using Immutive.StateMachines;

var counter = new StateMachine<int, int>(
    initial: 2,
    decide: (count, delta) => delta is -1 or 1
        ? Decision<int>.Accept(count + delta)
        : Decision<int>.Reject("Use +1 or -1."),
    isValid: count => count is >= 0 and <= 3);

var state = counter.Initial;
foreach (var delta in new[] { 1, 1, 0, -1 })
{
    var result = counter.Step(state, delta);
    state = result.State;
    Console.WriteLine($"{state} {result.Error ?? "OK"}");
}
```

```text
3 OK
3 Invalid target state.
3 Use +1 or -1.
2 OK
```

`Initial` は検査済みの出発点です。現在値は呼び出す側が持ちます。`Step` はまず元の状態を検査し、許される場合だけ `decide` を1回呼びます。`Accept` の提案が `isValid` に通れば `Accepted` が真になり、`State` が次の値になります。拒否時の `Error` は説明用です。

| 状況 | 結果と対処 |
| --- | --- |
| 初期値が制約に違反 | コンストラクターで `ArgumentException`。初期値か制約を確認します。 |
| 元の値が制約に違反 | `Invalid source state.` で拒否。無効な元の値をそのまま返すため、正しい保存値から復元します。 |
| 業務上の拒否 | `Reject` に渡した理由を返します。入力を修正できます。 |
| 提案が制約に違反 | `Invalid target state.` で拒否。元の値を保ちます。 |
| `default` を判断として返した | `InvalidOperationException`。すべての経路で `Accept` か `Reject` を返します。 |

`isValid` を省くと状態の制約検査はありません。型引数は非 null です。状態、入力、外部操作の記述は内部まで不変にし、判断と制約は純粋な関数にしてください。参照先を変更してしまうコードを自動検出したり、元に戻したりする機能はありません。例外は呼び出し側に伝わります。

## 実行と導入

.NET 10 SDK を使います。ZIP を展開したディレクトリで次を実行してください。[ソースだけを取得した場合](https://github.com/Immutive/Immutive/tree/spike/414-state-machines-alpha/docs/experiments/state-machines) は先に `dotnet pack src/Immutive.StateMachines -c Release` で `packages` にパッケージを作ります。

```sh
dotnet run --project samples/Counter -c Release
dotnet run --project samples/Operations -c Release
```

最初の実行結果は上の4行です。次のプログラムでは、注文の明細編集、装置への払出し依頼、データの取込み、レポートの発行を試します。各例は通常時と応答喪失時の状態、拒否時の無送信、同じ依頼の再提出を検査します。

既存の .NET 10 プロジェクトでは、`/path/to/packages` を nupkg のあるディレクトリの絶対パスに置き換えます。今後の新規復元でもそのフォルダーを NuGet のソースに含めてください。パッケージに外部依存はありません。

```sh
dotnet add package Immutive.StateMachines --version 0.1.0-alpha.1 --source /path/to/packages
```

## 装置が応答しなくなったとき

8 個から 3 個を払い出す判断を一度書き、送信は別の処理に任せます。ここでは装置側の操作後に応答が失われます。[samples/Operations](https://github.com/Immutive/Immutive/tree/spike/414-state-machines-alpha/docs/experiments/state-machines/samples/Operations) の `Business.cs` と `MemoryAdapters.cs` を同じプロジェクトに置き、`Program.cs` として実行できます。

```csharp
using Immutive.StateMachines;
using Operations;

var station = new StateMachine<Device.Station, Device.Release, Device.Dispense>(
    new(8), Device.Decide, s => s.Stock >= 0);
var journal = new MemoryStore<Device.Station, Device.Release, Device.Dispense>();
var endpoint = new SimulatedEndpoint<Device.Dispense>(ReplaySafety.None, loseFirstReply: true);
DurableMachine<Device.Station, Device.Release, Device.Dispense> Open()
    => new(station, "station-1/v1", journal, endpoint);

var first = Open().Submit("release-17", station.Initial, new(3, GuardClosed: true));
Console.WriteLine($"{first.Status} stock={first.State.Stock} calls={endpoint.Calls}");
var recovered = Open().Resume("release-17");
Console.WriteLine($"{recovered.Status} stock={recovered.State.Stock} calls={endpoint.Calls}");
```

```text
Uncertain stock=8 calls=1
NeedsReview stock=8 calls=1
```

装置で実際に残っている数は不明です。8 はこの依頼の開始時のローカル値です。`None` のため再送せず、人による確認を求めます。模擬装置を `Deduplicated` にすると、同じ ID で再送し、2回の呼び出しで払出しは1回、復旧結果は `Completed`、在庫は 5 になります。メモリ上の例でホストを作り直しています。実際の装置は使用しません。

`StateMachine<S, I, E>` の `Step` は次の状態と外部操作 `E` を提案します。`Effect` は受理時だけ読めます。`DurableMachine<S, I, E>` が `Submit` で提案を記録し、送信前に記録を `Prepared` から `Dispatching` へ原子的に進めます。装置の `Confirmed` と `Completed` の保存が共に成功したときだけ、次の状態が確定します。保存済みの依頼は `Resume` で最新の記録を読み、制約を再検査し、保存済みの操作を使います。業務判断は再実行しません。

| `ExecutionStatus` | 呼び出し側の対応 |
| --- | --- |
| `Completed` | この依頼の結果です。現在処理中の依頼と版が一致するときだけ反映します。 |
| `Rejected` | 元の値と理由を返します。送信も新しい記録もありません。 |
| `Uncertain` | 届かなかった場合と応答だけ失った場合があります。同じ ID で `Resume` します。 |
| `NeedsReview` | 自動処理は終了です。外部で結果を照合し、解決するまで次の依頼を止めます。 |
| `Conflict` | ID、元の値、入力、定義、保証、記録や更新競合を調べます。送信済みの可能性があります。 |
| `NotFound` | ID に対応する記録がありません。ID と保存先を確認し、記録前の中断と確定できた場合に元の依頼を再提出します。 |

`Conflict` と `NotFound` では `HasState` が偽で、`State` の読み取りは例外になります。`Uncertain` と `NeedsReview` の値は依頼時の元の値です。保存や送信の例外が出ても新しい ID でやり直さず、同じ ID の記録を確認してください。

### 成立に必要な条件

- ホストが対象ごとに未解決の依頼を1件に制限します。再起動をまたいで依頼 ID、元の状態、入力を追跡し、確定した版だけから次へ進めます。8 → 5 の A、5 → 2 の B が完了した後、`Resume("A")` が返すのは 5 です。最新値 2 の管理はホスト側にあります。
- ID は一意で再利用しません。同じ ID の `Submit` には、同じ元の状態と入力が必要です。`EqualityComparer<T>.Default` が業務上の同一性を表す型を使います。規則、保存形式、対象機器や意味が変わる場合は定義 ID も変え、古い依頼は元の定義で解決します。
- `ITransitionStore` は信頼できる永続記録です。最新の読み取り、未登録時だけの作成、段階の条件付き更新を保証し、永続化後に成功を返します。読み取り失敗時は例外にします。記録は段階以外を書き換えず、再送があり得る間は保持します。内容の破損や改ざんを完全には検査できません。
- `IEffectHandler` は実際に成立する保証を申告します。`Deduplicated` は相手側がキーと効果を一体で永続化します。`Idempotent` は同じ操作が複数回届いても、遅延や付随処理を含めて無害な場合に限ります。古い上書きには版の照合も必要です。どちらも保証できなければ `None` を使います。送信直前に停止した場合でも要確認になり得ます。
- 1回の呼び出しにつき送信は最大1回です。同期処理で扱える外部操作は1遷移に1つです。実機の安全装置、物理的な電源断への耐性、複数操作の一括確定、要確認からの手動解決、並行更新の調停は含みません。

## 短い遷移を繰り返す場合

測定して呼び出しのコストが問題になった場合は、同じ判断を小さな値型に置けます。`Step` は同じ検査を通ります。初期値を保持しないため、最初の値も呼び出し時に検査します。

```csharp
using Immutive.StateMachines;

var rule = new CounterRule();
Console.WriteLine(rule.Step(2, 1).State);

readonly struct CounterRule : ITransitionRule<int, int>
{
    public bool IsValid(int count) => count is >= 0 and <= 3;
    public Decision<int> Decide(int count, int delta) => delta is -1 or 1
        ? Decision<int>.Accept(count + delta)
        : Decision<int>.Reject("Use +1 or -1.");
}
```

```text
3
```

## 検証と性能

.NET 10 SDK と Python 3.10 以降を使います。順に、ソースからの検証、同梱パッケージの検証、再計測です。いずれも新しい作業場所でローカル復元します。

```sh
python3 -B verify.py
python3 -B verify.py --package packages/Immutive.StateMachines.0.1.0-alpha.1.nupkg
python3 -B verify.py --measure artifacts/measurements
```

日英の3例を個別にビルドし、54通りの入力と状態、型違いによるコンパイルエラー、26か所の例外、模擬装置の処理後に3回のプロセス終了と6回の再起動を確認します。実ファイルへの書き込みの途中で電源を切る試験は含みません。

[測定記録](https://github.com/Immutive/Immutive/tree/spike/414-state-machines-alpha/docs/experiments/state-machines/evidence) は Linux x64、Xeon Platinum 8370C、SDK 10.0.405、ランタイム 10.0.16 で取得しました。Release、論理 CPU 1つ、階層型コンパイル無効です。各条件を5プロセスで実行し、各プロセスで4組の予熱後に実行順を交互にして16組を計測しました。時間は1件あたりの ns の中央値、倍率は各組の α 版 ÷ 手書きの中央値です。計測スレッドのマネージド割り当ては両者とも計測区間で最大 0 B でした。

| 条件 | 手書き | α 版 | 倍率 |
| --- | ---: | ---: | ---: |
| ラムダ・成功 | 2.75 | 13.10 | 4.79× |
| ラムダ・拒否混在 | 3.25 | 12.70 | 3.97× |
| 値型・成功 | 2.82 | 3.16 | 1.07× |
| 値型・拒否混在 | 3.15 | 3.72 | 1.15× |
| 記録付き・通常 | 85.83 | 105.77 | 1.26× |
| 記録付き・応答喪失と復旧 | 95.98 | 133.89 | 1.40× |

ローカル処理は元の状態、入力、提案先を同じ条件で検査する整数の遷移を1組あたり各100万件実行しました。拒否混在では入力の取消しと範囲外の提案が入ります。記録付きは独立した5万件の依頼で、同じメモリ上の保存先と送信先を使い、応答喪失が0回か1回の場合に特化した手書き処理と比べました。初期化、ID 生成、実際の保存や通信は含みません。各回で結果も照合します。数値はこの処理と環境での測定値です。

試用向けの α 版で、API と保存形式には互換性の保証がありません。
