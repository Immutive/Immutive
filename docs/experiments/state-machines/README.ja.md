# Immutive.StateMachines

[English](README.md) · .NET 10 · 0.1.0-alpha.5 · ローカル試用版

普通の C# で判断を一度定義し、外部操作の応答が消えても、再送できる条件を確認してから復旧できます。

α5 の[倉庫の例](#片方の倉庫が応答しなくても出荷を続ける) では、独立した依頼の保存をまとめ、応答を失った依頼だけを照合します。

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

.NET 10 SDK を使います。索引版と倉庫の例には Linux と SQLite 3.37 以降も必要です。ZIP を展開したディレクトリで次を実行してください。[ソースだけを取得した場合](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines) は先に `dotnet pack src/Immutive.StateMachines -c Release` で `packages` にパッケージを作ります。

```sh
dotnet run --project samples/Counter -c Release
dotnet run --project samples/Operations -c Release
dotnet run --project samples/Recovery -c Release
dotnet run --project samples/Local -c Release
dotnet run --project samples/Indexed -c Release
dotnet run --project samples/Group -c Release
```

最初の実行結果は上の4行です。次のプログラムでは、注文の明細編集、装置への払出し依頼、データの取込み、レポートの発行を試します。各例は通常時と応答喪失時の状態、拒否時の無送信、同じ依頼の再提出を検査します。4業務とも同じ `ReconcileFromFile` で外部の記録を照合し、再オープン後も送信が1回であることを確かめます。

既存の .NET 10 プロジェクトでは、`/path/to/packages` を nupkg のあるディレクトリの絶対パスに置き換えます。今後の新規復元でもそのフォルダーを NuGet のソースに含めてください。NuGet の追加依存はありません。索引版と倉庫の例、一括検証は Linux と libsqlite3.so.0（SQLite 3.37 以降）を使います。

```sh
dotnet add package Immutive.StateMachines --version 0.1.0-alpha.5 --source /path/to/packages
```

## 装置が応答しなくなったとき

装置が8個から3個を払い出した後、応答が届かない例です。記録の保持期限は24時間です。23時間後なら再送し、24時間後と48時間後は停止します。実機は使いません。[業務判断 Device.Decide](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/samples/Operations/Business.cs) は閉じたガードと数量を確認して、次の在庫と払出し依頼を返します。このファイルを同じプロジェクトに置いて実行できます。

```csharp
using Immutive.StateMachines;
using Operations;

var machine = new StateMachine<Device.Station, Device.Release, Device.Dispense>(
    new(8), Device.Decide, s => s.Stock >= 0);
var release = new Operation<Device.Station, Device.Release, Device.Dispense>(
    machine, "release/v1",
    new Assumptions(TimeSpan.FromHours(48), TimeSpan.Zero, RecoveryWithinWindow: true),
    Guarantee.AtMostOnce);

foreach (int hours in new[] { 23, 24, 48 })
{
    var device = new Simulator();
    var journal = new OperationJournal<Device.Station, Device.Release, Device.Dispense>(
        "station-1", machine.Initial);
    var runner = release.Bind(journal, device, device);
    var first = await runner.ExecuteAsync("A", 0, new(3, GuardClosed: true));
    var next = runner.Execute("B", 0, new(1, GuardClosed: true));

    device.Hour = hours;
    var recovered = runner.Resume("A");
    Console.WriteLine($"{hours}h {first.Status} {next.Status} {recovered.Status} " +
        $"stock={runner.Current.State.Stock} writes={device.Writes}");
}

sealed class Simulator : TimeProvider, IReceiver<Device.Dispense>
{
    private readonly Dictionary<RequestKey, int> applied = new();
    public int Hour { get; set; }
    public int Writes { get; private set; }
    public ReceiverContract Contract => new(ReplaySafety.Deduplicated, TimeSpan.FromHours(24));
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddHours(Hour);

    public EffectOutcome Apply(RequestKey key, Device.Dispense effect, CancellationToken token)
    {
        if (!applied.TryGetValue(key, out int first) || Hour - first >= 24)
        {
            applied[key] = Hour;
            Writes++;
            return EffectOutcome.Unknown;
        }
        return EffectOutcome.Confirmed;
    }

    public async ValueTask<EffectOutcome> ApplyAsync(
        RequestKey key, Device.Dispense effect, CancellationToken token)
    {
        await Task.Yield();
        return Apply(key, effect, token);
    }
}
```

```text
23h Uncertain Busy Completed stock=5 writes=1
24h Uncertain Busy NeedsReview stock=8 writes=1
48h Uncertain Busy NeedsReview stock=8 writes=1
```

`Uncertain` は初回の応答がなく結果不明、`Busy` は未解決の A が B を止めたことを示します。`NeedsReview` の 8 はローカルの確定値です。実際の残数は自動判定できません。`writes` は模擬装置で観測した回数で、再送判断には使いません。各行は独立した模擬実験です。例では待ち時間の上限をゼロとし、仮想時計を手で進めています。現場では実測と契約に基づく上限が必要です。

### 何を引き受けるか

- `StateMachine<S,I,E>.Step` は外部操作の計画だけを作ります。`Operation` が同じ判断を同期・非同期・探索で使います。1遷移に1操作です。注文編集と報告は同じ結果の再適用を許す `SameOutcome`、払出しと加算は2回の物理的な書き込みも禁じる `AtMostOnce` を使います。
- `Execute` と `ExecuteAsync` に同じ論理依頼の ID、元の版、入力を渡します。拒否なら `Rejected` で新規記録と送信はありません。受理すれば対象ごとに1件だけ未解決の計画を保存し、送信します。保存は同期、受け手は同期または非同期です。1回の呼び出しで試す送信は最大1回です。
- `Resume` と `ResumeAsync` は同じ ID の計画を再利用します。判断の再計算はありません。自動処理では受け手の `Confirmed` と完了記録の保存後に `Completed` となり、現在値と版が進みます。`Resume("A")` は A の当時の結果です。8 → 5 → 2 と進んだ後、A の結果は 5、`runner.Current.State` は 2 です。
- `Conflict` は版や同一 ID の内容、定義、相手の宣言などが一致しない場合、`NotFound` は依頼が見つからない場合です。いずれも `Busy` と同様に `HasState` が偽です。未送信と決めつけず、保存先と現在値を確認してください。
- 取消しや例外は呼び出し側に伝わります。受付前なら記録はなく、送信後は実行済みの可能性があります。同じ ID と最新の記録で確認します。相手から確定応答が返った後の取消しで成功を隠しません。`NeedsReview` は自動復旧の終点です。新しい ID でのやり直しを止め、外部で照合します。照合手順は下のファイルの例で示します。

### 前提と保証を照合する

`release.Analyze(device.Contract)` で、相手の自己申告と要件を比較できます。再送判断までの上限を W、各判断から相手が操作を確定するまでの最大時間を D、初回適用からキーを保持する時間を R とすると、全期間を覆う条件は **R > W + D** です。期限ちょうどでキーが失効するため、`RequiredRetention` は表現可能なら W + D + 1 tick を返します。D にはローカルの停止、初回記録、通信も含みます。

- 既定は安全な範囲でだけ再送します。`CanReplay` は実際の経過時間 E について 0 ≤ E ≤ W かつ E < R − D を検査します。未申告の保持期間や遅延上限では重複排除に頼りません。`Idempotent` は遅延した上書きや二次的影響まで無害な場合に限り、`SameOutcome` で使えます。
- `CoversWindow` は安全に再送できる期間、`CompletionSupported` は期限内にホストが再開し、正常な送受信と永続化ができるという追加の仮定を含む判定です。`Bind(..., requireAutomaticCompletion: true)` は条件不足なら送信前に `Limitation` の理由で拒否します。この例の24時間の装置では拒否します。実装が宣言通り動くことや、復旧時刻を証明する機能はありません。
- `OperationJournal` の既定はメモリ上です。組み込みのファイル以外の保存先を使う場合は、記録を不可分に永続化してから返す `append` と、同じ初期値からの全履歴 `history` が必要です。書き込み例外後は利用を禁止し、正本から再構築します。[再起動テスト](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/RestartV2) は書き込みの間でプロセスを終了します。途中で壊れた媒体や実機の電源断は対象外です。
- 対象ごとに全プロセスを通じて1つの所有者だけが同じログを使います。複数ランナーは同じジャーナルを共有します。ログを途中で切らず、ID を再利用せず、状態・入力・作用は永続化前後で値の等価性を保ちます。規則、機器や保存形式の変更時は定義 ID を変え、以前の未完了分を元の定義で解決します。履歴使用量は依頼数に比例します。
- 同一キーと効果を相手が原子的に記録し、1回の呼び出しに隠れた重複送信がなく、再起動をまたいで経過時間を過小評価しないことが必要です。負の経過時間は拒否しますが、`TimeProvider.System` だけでは時計のずれを防げません。安全装置や作業直前の物理的なガードは受け手が別途保証します。
- [α1](https://github.com/Immutive/Immutive/blob/7189f3bdceba3ec8fb9c8347755c273cf1dd4498f30525b8610c875ac2fcb965/docs/experiments/state-machines/README.ja.md) の `DurableMachine` は依頼ごとの比較用に残しました。期限、対象ごとの受付、現在値の管理には `Operation` を使ってください。

## ファイルから再開し、要確認の依頼を解決する

[この例](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/samples/Local/Program.cs) では在庫8の装置が3個を払い出し、返事だけが消えます。ホストはファイルを開き直し、送信を止めて装置の独立した記録を照会します。確認後に別の1個を払い出します。装置はメモリ上のシミュレーターです。

```csharp
using Immutive.StateMachines;
using Journal = Immutive.StateMachines.OperationJournal<int, int, int>;

var machine = new StateMachine<int, int, int>(8, (stock, count) => count > 0
    ? Decision<int, int>.Accept(stock - count, count)
    : Decision<int, int>.Reject("Use a positive quantity."), stock => stock >= 0);
var release = new Operation<int, int, int>(machine, "release/v1",
    new Assumptions(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);

var device = new SimulatedDevice();
var folder = Directory.CreateTempSubdirectory();
var path = Path.Combine(folder.FullName, "station.log");
try
{
    using (var journal = Journal.CreateFile(path, "station", machine.Initial))
    {
        var app = release.Bind(journal, device);
        Console.WriteLine(app.Execute("A", 0, 3).Status);
    }

    // The device has its own records and survives closing the host.
    using (var journal = Journal.OpenFile(path, "station", machine.Initial))
    {
        var app = release.Bind(journal, device);
        if (journal.Pending is not { } plan) return;
        var review = app.RequestReview(plan.Key, plan.Version);
        Console.WriteLine(review.Status);
        if (review.Status != ExecutionStatus.NeedsReview) return;
        var proof = device.CheckReceipt(plan.Key, plan.Version, plan.Effect);
        if (proof is null) return;
        var result = app.Resolve(proof);
        Console.WriteLine($"{result.Status} stock={app.Current.State}");
        if (result.Status != ExecutionStatus.Completed) return;
        var next = app.Execute("B", app.Current.Version, 1);
        Console.WriteLine($"{next.Status} stock={app.Current.State} writes={device.Writes}");
    }
}
finally
{
    // Only this demo deletes its disposable data.
    folder.Delete(recursive: true);
}

sealed class SimulatedDevice : IReceiver<int>
{
    private readonly List<(RequestKey Key, int Quantity)> dispensed = [];
    public int Writes => dispensed.Count;
    public ReceiverContract Contract => new(ReplaySafety.None);

    public EffectOutcome Apply(RequestKey key, int quantity, CancellationToken token)
    {
        dispensed.Add((key, quantity));
        return Writes == 1 ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int quantity, CancellationToken token) =>
        new(Apply(key, quantity, token));

    // Each call finishes synchronously, with no delayed deliveries in this simulation.
    public ResolutionEvidence? CheckReceipt(RequestKey key, long version, int quantity) =>
        dispensed.Count(row => row.Key == key) == 1 && dispensed.Contains((key, quantity))
            ? new(key, version, Resolution.Applied, "station/receipt/" + key.RequestId)
            : null;
}
```

```text
Uncertain
NeedsReview
Completed stock=5
Completed stock=4 writes=2
```

- `journal.Pending` で未解決の計画を送信せずに読み取れます。`RequestReview(key, version)` は再送を凍結します。時間切れで `NeedsReview` に進んだ場合も同じです。公開済みの状態は `Current` で確認します。
- `Resolve(evidence)` は照合済みの対象・依頼 ID・元の版が合う場合に結果と根拠の参照を記録します。`Applied` は提案を確定し、`NotAppliedAndFenced` は元の値を保って `NotApplied` を返します。どちらも版を1つ進め、ID を閉じます。同じ証拠を再提出すると当時の結果が返り、異なる内容は `Conflict` です。参照は `journal.FindResolution("A")` で調べられます。
- 外部記録の真正性、依頼の内容、遅延到着の影響はアプリ側で検証します。未実行の確定には、将来届いても相手が適用しない保証が必要です。検索結果が空、応答がない、時間が経過したというだけでは保留を続けます。[別プロセスでの検査](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/Disk) では装置が当該キーを拒否する記録を先に作ります。
- `CreateFile` は新規作成専用、`OpenFile` は既存の正本専用です。対象・モデルの型とアセンブリ・初期値の一致が必要です。開けないときにファイルを作り直すと重複の危険があります。例の一時ファイル削除はデモ専用です。実際は対象ごとに同じ保護されたパスを維持し、処理終了後に `Dispose` します。
- ローカルファイルは平文です。1レコードは厳密な JSON で最大16 MiB、書き込み前に値が往復できるか検査します。等価性に業務上重要な全情報を含め、根拠の参照に秘密を入れないでください。各記録と再オープン時に `Flush(true)` を実行します。ファイルの排他に従う単独所有者、ディレクトリの永続性、ストレージの同期保証が前提です。
- 途中で切れたレコード、チェックサム不一致、不正な順序は停止し、切り詰めません。SHA-256 では完全な末尾レコードの削除、古いコピーへの巻き戻し、意図的な書換えを防げません。検査では版2に進んだ後でも、版1までの完全なコピーを正常に開けます。正本を確立できなければ停止を続けます。実機の電源断や複数ホストの排他は検証外です。

## 全履歴を読まずに再開する

注文の明細数量を A で2から3に、B で再び2に戻します。A の照会結果は注文の改訂5、最新は改訂6です。改訂5の古いコピーを、最新の照合用ファイルと組み合わせて開くと停止します。[業務判断](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/samples/Operations/Business.cs) を同じプロジェクトに入れてください。

Linux とシステムの SQLite 3.37 以降（`libsqlite3.so.0`）を使う実験です。**業務データと照合用ファイルの両方を元に戻せる環境では、巻き戻しを防げません。** 例では一時フォルダーを使い、装置や実際の注文は操作しません。

```csharp
using Immutive.StateMachines;
using Operations;
using Journal = Immutive.StateMachines.OperationJournal<Operations.Edit.Order, Operations.Edit.Change, Operations.Edit.SaveOrder>;

var initial = new Edit.Order(4, 50, new(5, new(2, 10), new(1, 5)));
var edit = new Operation<Edit.Order, Edit.Change, Edit.SaveOrder>(
    new(initial, Edit.Decide), "edit/v1",
    new Assumptions(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);
var receiver = new OrderService(initial);
var demo = Directory.CreateTempSubdirectory();
var data = Path.Join(demo.FullName, "orders.db");
var witness = Path.Join(demo.FullName, "protected.db");
try
{
    using (var journal = Journal.CreateIndexed(data, witness, "order-7", initial))
    {
        var app = edit.Bind(journal, receiver);
        var a = app.Execute("A", 0, new(4, 0, 3));
        Console.WriteLine($"A {a.Status} revision={a.State.Revision}");
    }

    // Copy only a closed database. A real service protects the witness independently.
    var old = Path.Join(demo.FullName, "old.db");
    File.Copy(data, old);
    using (var journal = Journal.OpenIndexed(data, witness, "order-7", initial))
    {
        var app = edit.Bind(journal, receiver);
        var b = await app.ExecuteAsync("B", 1, new(5, 0, 2));
        Console.WriteLine($"B {b.Status} revision={b.State.Revision}");
    }

    using (var journal = Journal.OpenIndexed(data, witness, "order-7", initial))
    {
        var app = edit.Bind(journal, receiver);
        var historical = app.Resume("A");
        var current = app.Current;
        Console.WriteLine($"A receipt={historical.State.Revision} current={current.State.Revision} writes={receiver.Writes}");
        if (current.Version != 2 || current.State.Group != initial.Group || current.State.Revision != 6 ||
            app.Execute("C", 0, new(4, 0, 1)).Status != ExecutionStatus.Conflict || receiver.Writes != 2)
            throw new InvalidOperationException("Stale update");
    }

    try
    {
        using var stale = Journal.OpenIndexed(old, witness, "order-7", initial);
        throw new InvalidOperationException("Accepted an old snapshot");
    }
    catch (InvalidDataException) { Console.WriteLine("Stale snapshot refused"); }
}
finally { demo.Delete(recursive: true); } // Only the demo discards its files.

sealed class OrderService(Edit.Order order) : IReceiver<Edit.SaveOrder>
{
    public int Writes { get; private set; }
    public ReceiverContract Contract => new(ReplaySafety.None);
    public EffectOutcome Apply(RequestKey key, Edit.SaveOrder save, CancellationToken token)
    {
        if (order.Revision != save.ExpectedRevision) throw new InvalidOperationException("Wrong revision");
        order = save.Value;
        Writes++;
        return EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, Edit.SaveOrder save, CancellationToken token) =>
        new(Apply(key, save, token));
}
```

```text
A Completed revision=5
B Completed revision=6
A receipt=5 current=6 writes=2
Stale snapshot refused
```

### 保存先の条件

- `CreateIndexed` は両方のファイルが新規のときだけ使います。`OpenIndexed` は初期値・対象名・モデルの型を照合します。受付前の状態と未解決の計画は一つの行に入り、`Pending` から確認できます。過去の結果は必要なときだけ ID で引きます。ID は捨てず、保存量は件数とともに増えます。
- 受付と確定で通常2回コミットします。各回で現在値と別ファイルの照合値を以前の値に一致する場合だけ更新し、確定時は同じトランザクションに結果を追加します。ユーザーの業務上の版が進まない受付や要確認にも、新しい識別子を割り当てます。以前の値に戻る変更や、同じ版から分かれた別の履歴も区別します。
- 照合値は識別子を含む現在の行の SHA-256 です。保護するのはこの値を持つ別ファイルの最新性です。主ファイルだけが古い一貫したコピーへ戻った場合、再開時に拒否します。両ファイルの同時復元や意図的な改変、過去の結果だけの欠落・混在までは検出できません。過去の行のチェックサムは照会時に確認します。開けなければ再作成せず、正本と外部の記録を照合してください。
- 信頼できるローカルの同じファイルシステムで、SQLite の複数ファイルの一括コミット、両 DB の DELETE モードと FULL 同期を前提とします。WAL、ネットワーク共有、複数ホストは対象外です。保護用ファイルは業務データの復元対象から独立して管理し、稼働中や復旧途中にファイルを入れ替えたり、SQLite の復旧ファイルを削除したりしないでください。
- 1対象に1所有者、安定した専用パスを使い、ハードリンクや別名、ロックの削除を禁止します。処理中は両方の `.owner` を排他保持します。ファイルは平文です。JSON の等価性、1件16 MiB の上限は現在の行全体にも適用されます。非同期実行でも記録は同期です。物理媒体の耐障害性は未検証です。

## 片方の倉庫が応答しなくても出荷を続ける

東西の倉庫に別々の在庫があります。[実行例](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/samples/Group/Program.cs) では、注文17の西の出荷だけ応答を失います。再起動後、東は注文18を処理できます。西では注文18を保留し、注文17を再送せずに出荷記録を確認します。外部の出荷記録は、ここでは開き直しても残るメモリ上の模擬データです。

```csharp
using Immutive.StateMachines;
using Group = Immutive.StateMachines.IndependentGroup<int, int, int>;

var stock = new Dictionary<string, int> { ["East"] = 8, ["West"] = 5 };
var release = new Operation<int, int, int>(
    new(0, (s, qty) => qty > 0 ? Decision<int, int>.Accept(s - qty, qty)
                              : Decision<int, int>.Reject("Positive quantity required"),
        s => s >= 0),
    "release/v1", new(TimeSpan.Zero, null, false), Guarantee.AtMostOnce);
var warehouse = new Warehouse();
var demo = Directory.CreateTempSubdirectory();
var data = Path.Join(demo.FullName, "stock.db");
var witness = Path.Join(demo.FullName, "protected.db");
try
{
    using (var group = Group.Create(data, witness, stock, release, warehouse))
    {
        var first = group.Execute(new("East", "order-17", 0, 3), new("West", "order-17", 0, 2));
        Console.WriteLine($"East {first[0].Status}, West {first[1].Status}");
    }

    using (var group = Group.Open(data, witness, stock, release, warehouse))
    {
        var next = group.Execute(new("East", "order-18", 1, 1), new("West", "order-18", 0, 1));
        Console.WriteLine($"East {next[0].Status}, West {next[1].Status}");
        var west = group.For("West");
        Console.WriteLine($"West {west.Resume("order-17").Status}");
        if (group.Pending("West") is { } plan &&
            warehouse.Shipped.TryGetValue(plan.Key, out var shipment) && shipment.Units == plan.Effect)
        {
            var result = west.Resolve(new(plan.Key, plan.Version, Resolution.Applied, shipment.Receipt));
            Console.WriteLine($"West {result.Status}, units={result.State}, calls={warehouse.Calls}");
        }
    }
}
finally { demo.Delete(recursive: true); } // Only the demo discards its files.

sealed class Warehouse : IReceiver<int>
{
    public ReceiverContract Contract => new(ReplaySafety.None);
    public int Calls { get; private set; }
    public Dictionary<RequestKey, (int Units, string Receipt)> Shipped { get; } = [];

    public EffectOutcome Apply(RequestKey key, int units, CancellationToken token)
    {
        Shipped.Add(key, (units, $"shipment-{++Calls}"));
        return key.ResourceId == "West" ? EffectOutcome.Unknown : EffectOutcome.Confirmed;
    }

    public ValueTask<EffectOutcome> ApplyAsync(RequestKey key, int units, CancellationToken token) =>
        new(Apply(key, units, token));
}
```

```text
East Completed, West Uncertain
East Completed, West Busy
West NeedsReview
West Completed, units=3, calls=3
```

西の残数は5個から3個になり、送信回数は東2回、西1回です。西の注文18は `Busy` で未受付です。続けるときは、確定後の版を読み直してから、依頼を出すか判断します。現場では対象と依頼 ID、数量が一致する信頼できる出荷記録が必要です。記録を読めないときは未解決のままにします。

### どの依頼をまとめるか

- **同じ在庫の残数や上限を共有する依頼は1対象にまとめます。** 在庫1個に別の名前を2つ付けると両方で1個ずつ払い出せます。独立性は外部の副作用も含めてアプリ側が確認します。全件の成功が必要な振替などには使えません。
- 上の索引版と同じ保存条件で、新しい2ファイルを使います。1つの所有者、同じ業務規則、同じ受信側、固定の対象一覧を前提とします。`Open` は全対象の初期値と最新の記録を検査するため、対象数に応じて費用が増えます。業務データと照合用ファイルが同時に戻ると検知できません。
- すでに届いた依頼を `(対象, 依頼ID, 期待する版, 入力)` で渡します。ID の範囲は対象ごとです。同一対象の重複や未知の対象は送信前に例外になります。業務上の拒否や版違いは各件の結果で分かります。実行中の別の書き込みにはグループ全体で `Busy` を返します。
- 一括実行は同期です。受け付けた全件を保存し、入力順に送信します。確定できた分だけを一緒に保存して、最後に全件の結果を入力順で返します。遅い相手がいると先頭の結果も待たされます。上限 D には保存や先行する依頼の待ち時間も含めます。
- 応答不明でも後続を試します。例外なら送信を止め、確認済みの分を保存して例外を伝えます。未送信の分も含めて残りの受付は未解決です。受信側の宣言変更時は `Conflict` でも受付済みのことがあります。保存に失敗したら全体を閉じて開き直し、各対象の `Pending` と `Current` を確認します。
- 一括で同じ未解決依頼を渡しても状態を返すだけです。再送条件の判定は個別の `For(id).Resume` や `ResumeAsync` で行います。確認に進むには `RequestReview`、独立した証拠で解決するには `Resolve` を使います。

## 反例から再実行できるテストを作る

`Immutive.StateMachines.Testing.ReplayExplorer.Explore` は、業務判断、申告された契約、模擬した実際の動作を使い、短い操作列から試します。毎回ログから作り直し、実行中に B を受け付けないことも照合します。[呼び出し例](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/Integration/Search.cs) と [生成された回帰テスト](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/Generated/ReplayRegression.cs) を同梱しました。

- 0、23、24、48時間から単調に進む最大3回の試行について、未着、応答喪失、確認を組み合わせます。保持24時間の正しい申告は111列で完了17、要確認60、残り34は未確定です。72時間の正しい申告は147列で完了49、残り98は未確定です。終点が早いと探索列は減ります。これらの件数は確率ではありません。
- 実際は24時間、申告は72時間とすると、最初の処理後に応答を失って24時間後に再送する2手で重複します。この探索内で最短です。`GenerateRegression` の生成物をコンパイルし、装置と加算で申告を正したときに重複が消えることを確認します。
- 探索は即時到着、指定入力と時刻だけです。`WithinBounds` はその範囲内の結果です。予算切れは `BudgetExceeded`、入力自体が拒否されると `RejectedInput` です。別の反例として、同じ版と集計数でも対象の母集団が違えば支払済みかつ出荷済みの件数が2にも0にもなります。入力元の同一性は集計だけから判定できません。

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

.NET 10 SDK と Python 3.10 以降で、ソースからの検証、同梱版の検証、再計測ができます。4行目は任意で、Z3 と Immutive リポジトリの解析器を使います。

```sh
python3 -B verify.py
python3 -B verify.py --package packages/Immutive.StateMachines.0.1.0-alpha.5.nupkg
python3 -B verify.py --measure artifacts/measurements
python3 -B verify.py --z3 z3 --repo /path/to/Immutive
```

新しい復元先で nupkg と実行時の DLL を照合し、日英6例、コンパイルエラー、取消しや例外、ログの再構築、回帰テストの再生成と実行を検査します。ファイル版はプロセス強制終了2回と再オープン10回、従来のコールバック版はプロセス強制終了10回と新規起動30回、α1 は終了3回と新規起動6回を含みます。

- [形式検査](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/analysis/Proof/README.ja.md) は遅延と到着順を記号的に扱い、Z3 4.13.3 で時間条件を検査しました。C# で出力した504件が独立の判定と一致しました。任意の C# や実機の証明はしていません。
- [静的検査](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/analysis/Static/README.ja.md) で4件の時計依存と5件の可変参照を検出しました。型付きの4関数は Purity で戻り値が未確認です。検査用の値タプルへの置換は271例で結果が一致しても、元の型の証明にはなりません。

### α5 で独立した依頼をまとめる効果

Linux x64、.NET SDK 10.0.405、ランタイム10.0.16、SQLite 3.46.1 で、同じ保存処理の個別実行と比較しました。全件到着済みから結果が返るまでを各条件42回、実行順を入れ替えて測定しました。先頭と全件の時間、処理件数、呼び出しスレッドの管理メモリ割当は中央値です。p50 と p95 は全試行の依頼ごとに集計しました。模擬受信側は常に成功します。到着待ち、初期化、実際の通信は含みません。[手順](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/GroupCost/README.ja.md)・[全5,964件](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/evidence/group-cost.csv)・[集計](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/evidence/group-cost-summary.csv)

| 件数 | 末尾の追加待ち | 実行 | コミット | 先頭 ms | 全件 ms | 依頼 p50 / p95 ms | 件/秒 | B/件 |
|---:|---:|---|---:|---:|---:|---:|---:|---:|
| 1 | 0 ms | 個別 | 2 | 10.132 | 10.132 | 10.132 / 12.053 | 98.7 | 9464 |
| 1 | 0 ms | 一括 | 2 | 10.091 | 10.091 | 10.091 / 12.673 | 99.1 | 9504 |
| 2 | 0 ms | 個別 | 4 | 11.94 | 23.823 | 18.581 / 29.178 | 83.95 | 9464 |
| 2 | 0 ms | 一括 | 2 | 12.878 | 12.878 | 12.878 / 18.203 | 155.32 | 10080 |
| 8 | 0 ms | 個別 | 16 | 12.871 | 105.977 | 62.824 / 120.293 | 75.49 | 9464 |
| 8 | 0 ms | 一括 | 2 | 14.655 | 14.655 | 14.655 / 22.547 | 545.88 | 10000 |
| 32 | 0 ms | 個別 | 64 | 11.029 | 348.171 | 196.673 / 424.61 | 91.91 | 9492 |
| 32 | 0 ms | 8件ずつ | 8 | 12.847 | 52.351 | 32.652 / 72.412 | 611.27 | 10028 |
| 32 | 0 ms | 一括 | 2 | 16.99 | 16.99 | 16.99 / 29.312 | 1883.54 | 9960 |
| 8 | 50 ms | 個別 | 16 | 13.994 | 158.961 | 64.754 / 165.043 | 50.33 | 9464 |
| 8 | 50 ms | 4件ずつ | 4 | 14.794 | 81.841 | 48.268 / 92.794 | 97.75 | 10026 |
| 8 | 50 ms | 一括 | 2 | 66.483 | 66.483 | 66.483 / 74.753 | 120.33 | 10000 |

- 単発は待ち合わせがなく、一括 API の追加割当は40 B でした。画面の1件は個別実行で十分です。
- 32件を一括にした速度比の中央値は同じ回の個別実行に対して21.64倍です。先頭は約6 ms 遅くなります。処理件数を重視する一括取込に向きます。
- 末尾で50 ms 待つ例では、4件ずつに分けると最初の結果が約15 ms で返ります。全8件を一緒に返すと約66 ms です。遅い装置や例外があり得るときは分けてください。適切な件数はデータ量や機器の待ち時間で変わります。
- [手書きの期待値](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/GroupContracts/Program.cs) と16通りの組を照合し、[例外と競合](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/GroupEdges/Program.cs)、[13か所のプロセス強制終了と4通りのファイル不一致](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/GroupCrash/check.py) を検査しました。実機の電源断、任意の外部サービスの動作、手書き専用実装との性能差は未検証です。

### 200万件からの再開

以下は [α4 の測定記録](https://github.com/Immutive/Immutive/blob/c4449f130217c70846d2e3bfec0b63700bf05942ad26fbe4b8b35da720940909/docs/experiments/state-machines/README.ja.md) です。α5 の通常検証では小規模の再開テストを再実行します。

Linux x64、.NET SDK 10.0.405、ランタイム10.0.16、SQLite 3.46.1 で実測しました。[全測定](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/evidence/indexed-scale.csv)・[集計](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/evidence/indexed-summary.csv)・[検査コード](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/IndexedScale/Program.cs)。

| 確定 ID 数 | 全履歴の再生 | 索引版・初回 | 索引版・初期化後 | 索引版で読む行数 |
| ---: | ---: | ---: | ---: | ---: |
| 128 | 3.10 ms | 410 ms | 0.367 ms | 2 |
| 100,000 | 1.57 s | 412 ms | 0.427 ms | 2 |
| 2,000,000 | 31.43 s | 371 ms | 0.503 ms | 2 |

- 同じ整数の依頼に未解決1件を追加し、開始時の状態、未解決の計画、先頭・中央・末尾の過去の結果、要確認の解決と次の依頼を照合しました。時刻の計測範囲は開く処理、バインド、現在値と未解決の計画を取得するまでです。初回は別プロセス内で最初の1回で、プロセス起動自体は含めません。初期化後は7回の中央値、全履歴の再生は初期化後1回。階層型コンパイルを無効化し、OS キャッシュは消去していません。初回は JIT と JSON の準備の影響を受けます。
- 200万件で全履歴は4,000,002レコード、約1.57 GB。索引版は合計約901 MB、起動時に業務データを読むクエリは全表走査0ステップ、SQLite VM 14ステップ、返る値は879 B。物理 I/O、スキーマやリカバリファイルの読み取りはこの数に含めません。大きな未解決計画や状態はその大きさだけ読まれます。障害直後の SQLite の復旧時間は別に掛かります。
- 初期化後の再開時に計測スレッドで割り当てた管理メモリは全履歴で約6.32 GB、索引版で9,224 B。GC 後に残る増分は約253 MB と約2.2 KB の推定で、SQLite のネイティブメモリや OS キャッシュは含みません。過去3件の照会には全履歴のメモリ索引で約11 µs、SQLite で約166 µs 掛かりました。

### 障害と手書き版の比較

- [障害試験](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/IndexedCrash/check.py) で11か所の強制終了、8通りのファイルの取り違え、両方を元に戻すと B が失われる反例を検査しました。独立したプロセスで再開し、未解決なら別の依頼は止め、根拠を確かめた時だけ先へ進みます。
- [手書きのカウンター](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/tests/IndexedCost/Counter.cs) と API で同じ保存処理と模擬受信側を使い、8通りの書き込み中断と再開を比較しました。通常の1件に2コミット、条件付き更新は現在行と照合用の行で各2回、確定時の結果追加は1回でした。独立に設計した別の DB との性能比較は含みません。
- [8組ずつの計測](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/evidence/indexed-cost-summary.csv) では通常確定が手書き13.88 ms、API 14.88 ms、応答喪失と再送は14.72 ms と14.29 ms。組ごとの時間比の中央値はそれぞれ1.08倍、1.00倍です。通常は1対象16件、管理メモリ割当は両者とも約9.45 KB/件です。保存の同期処理が大きな費用です。従来の[α3 比較](https://github.com/Immutive/Immutive/blob/b930af7179e1b490969f32ea442a852f5ce09e994e7a0169e6a6b131de050a13/docs/experiments/state-machines/README.ja.md) は別の保存条件です。
- [再送条件の検査](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/analysis/Proof/README.ja.md) の対象は送信時刻と相手の保証です。ファイルの最新性や SQLite の実装を Z3 で証明したわけではありません。

### 追試

通常の `verify.py` は128件の規模で検査します。大量データの計測には空き容量4 GB 以上を見込みます。下の手順では実在する全件の JSON と ID 索引を一括で準備します。200万件の[準備時間](https://github.com/Immutive/Immutive/tree/spike/446-independent-commits/docs/experiments/state-machines/evidence/indexed-fixtures.txt) は約63秒で、200万回の外部操作と同期コミットの所要時間ではありません。測定後に一時データを削除します。

```sh
dotnet build tests/IndexedScale -c Release
python3 -B tests/IndexedScale/measure.py tests/IndexedScale/bin/Release/net10.0/IndexedScale.dll artifacts/large
dotnet build tests/IndexedCost -c Release
DOTNET_TieredCompilation=0 dotnet tests/IndexedCost/bin/Release/net10.0/IndexedCost.dll --measure > artifacts/cost.csv
python3 -B tests/IndexedCost/summarize.py artifacts/cost.csv
```
