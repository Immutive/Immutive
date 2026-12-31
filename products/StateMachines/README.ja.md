# Immutive.StateMachines

[English](README.md) · .NET 10 · 1.0.0-rc.1 · リリース候補

普通の C# で遷移を一度定義し、イベントを安全に処理してコマンドを受け取り、同じ定義で反例を探せます。

[4つのコマンドを試す](samples/Workflows/README.ja.md) · [API と障害対応](API.ja.md) · [検証と性能](#検証と性能)

## 上限を超えたら直前の値を保つ

0〜3 のカウンターに 1、1、0、−1 を順に渡します。2回目は上限を超え、3回目は入力そのものが無効です。どちらの後も値は 3 のままです。上限に達したときだけ通知コマンドが出るかも調べます。

```csharp
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Immutive.StateMachines.Decision;

var transition = new Transition<int, int, string>(
    initial: 2,
    decide: (count, delta) => delta switch
    {
        1 when count == 2 => Accept(3, "Limit reached"),
        1 or -1 => Accept(count + delta),
        _ => Reject("Use +1 or -1.")
    },
    isValid: count => count is >= 0 and <= 3);

var counter = transition.Start();
foreach (var delta in new[] { 1, 1, 0, -1 })
{
    var result = counter.Handle(delta);
    Console.WriteLine($"v{result.Version} {result.State} {result.Error ?? "OK"}");
    foreach (var command in result) Console.WriteLine(command);
}

var model = transition.Explore([-1, 0, 1], maxStates: 4);
var check = model.EveryStep((before, delta, step) => before + delta == 3 && delta == 1
    ? step.Accepted && step.Commands is ["Limit reached"]
    : step.Commands.IsEmpty);
Console.WriteLine(check.Verdict);
```

```text
v1 3 OK
Limit reached
v1 3 Invalid target state.
v1 3 Use +1 or -1.
v2 2 OK
Satisfied
```

`Transition` は初期値と純粋な判断を持つ不変の定義です。`Start()` ごとに独立した `StateMachine` が生まれます。`Handle` はイベントを1件処理し、結果とコマンドを一緒に返します。1回目は通知が1件、最後は0件で、どちらも受理です。途中の拒否では版も進みません。

- 拒否理由が不要なら `foreach (var command in counter.Handle(delta))` と直接書けます。取り出したコマンドの実行と実行順は呼び出し側の責務です。再列挙すると同じコマンドを再び読みます。
- `counter.Current` で状態と版を一緒に取得できます。並行入力の確定順は受理結果の `Version` で分かります。呼び出し側が結果を使う順は前後します。内部に配送キューはなく、結果を捨てたりプロセスが停止したりすると未処理のコマンドは失われます。
- 自分で状態を持つときは `transition.Step(state, delta)`、コマンドが不要なら `Transition<S,E>` を使います。[報告書と装置制御](samples/Commands/README.ja.md) は応答待ちや遅延した通知もイベントとして扱います。

| 状況 | 結果と対処 |
| --- | --- |
| 初期値が制約に違反 | コンストラクターで `ArgumentException`。初期値か制約を確認します。 |
| 元の値が制約に違反 | `Invalid source state.` で拒否。無効な元の値をそのまま返すため、正しい保存値から復元します。 |
| 業務上の拒否 | `Reject` に渡した理由を返します。入力を修正できます。 |
| 提案が制約に違反 | `Invalid target state.` で拒否。元の値を保ちます。 |
| `default` を判断として返した | `InvalidOperationException`。すべての経路で `Accept` か `Reject` を返します。 |

`isValid` を省くと状態の制約検査はありません。型引数は非 null です。状態、入力、外部操作の記述は内部まで不変にし、判断と制約は純粋な関数にしてください。参照先を変更してしまうコードを自動検出したり、元に戻したりする機能はありません。例外は呼び出し側に伝わります。

[予約受付の例](samples/Constrained/README.ja.md) は Invariants の生成した検査を使います。空席があるのに予約を拒む場合や、表示の更新を忘れた場合も検査します。

## 設計した状態機械を検査する

「一度承認すれば、編集した後でも公開できる」という誤りを見つけるには、承認と公開の間に編集を挟む必要があります。[報告書の例](samples/Verification/Program.cs) は、実行用の判断にこの誤りを入れ、最短の反例 `Approve → Edit → Publish` を修正前後の両方で再生します。全操作を拒否しても禁止事項は守れるので、公開できることも検査します。

上の `EveryStep` は、上限到達の通知が必要なときに1件だけ発行されたかを検査します。`EveryCommand` だけでは発行漏れを見つけられません。`model.CanReach(s => s == 0)` は `Satisfied` と最短列 `[-1, -1]` を返します。上限で探索が止まり、結論が出なければ `Inconclusive` です。アプリ本体から検査を呼び出す必要はありません。

[予約と取消](samples/Verification/Booking.cs) では、定員を守っても満員から戻れない誤りが見つかります。[モデル検査の前提と結果](API.ja.md#有限状態のモデル検査) で、操作の選び方、履歴の扱い、保証範囲を確認してください。

## 保存を見送ってもやり直せるようにする

入力の検査がすでにある場合は、確定した値を `History<T>` に渡すだけで編集履歴を持てます。12 を取り消して 10 に戻り、8 を候補にします。

```csharp
using Immutive.StateMachines;

var edits = new History<int>(10, capacity: 20);
edits = edits.Record(12);
if (edits.Move(-1) is { } undo) edits = undo;

var proposal = edits.Record(8);
Console.WriteLine($"{edits.Current} {edits.CanRedo}");
Console.WriteLine($"{proposal.Current} {proposal.CanRedo}");
```

```text
10 True
8 False
```

元の履歴では 12 に進めます。保存が成功したら `edits = proposal` で候補を採用し、12 への経路を捨てます。保存が失敗したら代入を見送ります。履歴はメモリ上にあり、保存や外部操作の取り消しはアプリが担当します。[同値、保持上限、版の扱い](API.ja.md#編集履歴)を確認してください。

## 実行と導入

[GitHub Releases](https://github.com/Immutive/Immutive/releases/tag/statemachines/v1.0.0-rc.1) から `Immutive.StateMachines.1.0.0-rc.1.nupkg` を空のフォルダーに保存し、SHA-256 を添付の `release.json` と照合します。同じ版を手元でビルド済みの場合は、復元前に `NUGET_PACKAGES` に新しいフォルダーを指定してください。

新しい .NET 10 プロジェクトで上のカウンターを試せます。`/path/to/packages` は保存先の絶対パスに置き換えます。パッケージを追加したら `Program.cs` をカウンターの例に置き換え、`dotnet run --no-restore` を実行します。最後に `Satisfied` と表示されます。

```sh
dotnet new console -n CounterApp -f net10.0 --no-restore
cd CounterApp
dotnet add package Immutive.StateMachines --version "[1.0.0-rc.1]" --source /path/to/packages
```

既存プロジェクトでは最後の1行だけを実行します。今後の新規復元でもそのフォルダーを NuGet のソースに含めてください。角括弧でパッケージの版を固定します。NuGet の追加依存はありません。索引版と倉庫の例、一括検証は Linux と libsqlite3.so.0（SQLite 3.37 以降）を使います。

[ソースツリー](https://github.com/Immutive/Immutive/tree/main/products/StateMachines) の `products/StateMachines` で .NET SDK 10.0.405（または同じ 10.0.4xx 帯の新しいパッチ）を使い、`dotnet pack src/Immutive.StateMachines -c Release` でローカルパッケージを作ります。最後の2例には Linux と SQLite 3.37 以降も必要です。

```sh
dotnet run --project samples/Counter -c Release
dotnet run --project samples/Commands -c Release
dotnet run --project samples/Edits -c Release
dotnet run --project samples/Verification -c Release
dotnet run --project samples/Operations -c Release
dotnet run --project samples/Recovery -c Release
dotnet run --project samples/Local -c Release
dotnet run --project samples/Independent -c Release
dotnet run --project samples/Indexed -c Release
dotnet run --project samples/Group -c Release
```

`Counter` は4件の結果と通知、検査結果を表示します。`Commands` は報告書と装置制御を試します。`Edits` は現在値と候補値をやり直しの可否とともに2行出力します。`Operations` では、注文の明細編集、装置への払出し依頼、データの取込み、レポートの発行を試します。各例は通常時と応答喪失時の状態、拒否時の無送信、同じ依頼の再提出を検査します。4業務とも同じ `ReconcileFromFile` で外部の記録を照合し、再オープン後も送信が1回であることを確かめます。

**nupkg だけで試す場合** は、書き込み可能な新しいフォルダーに展開し、[Directory.Build.props](Directory.Build.props) と `samples` の位置関係を保ちます。パッケージには復元元の設定がないため、展開したフォルダーで元の nupkg の保存先を指定します。別の例を試すときも、プロジェクトごとに復元して `--no-restore` で実行します。

```sh
dotnet restore samples/Workflows --source /path/to/packages
dotnet run -c Release --no-restore --project samples/Workflows -- grid first-plan new 20 1 5
```

## 装置が応答しなくなったとき

装置が8個から3個を払い出した後、応答が届かない例です。記録の保持期限は24時間です。23時間後なら再送し、24時間後と48時間後は停止します。実機は使いません。[業務判断 Device.Decide](samples/Operations/Business.cs) は閉じたガードと数量を確認して、次の在庫と払出し依頼を返します。このファイルを同じプロジェクトに置いて実行できます。

```csharp
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Operations;

var transition = new Transition<Device.Station, Device.Release, Device.Dispense>(
    new(8), Device.Decide, s => s.Stock >= 0);
var release = transition.AsOperation("release/v1",
    new Assumptions(TimeSpan.FromHours(48), TimeSpan.Zero, RecoveryWithinWindow: true));

foreach (int hours in new[] { 23, 24, 48 })
{
    var device = new Simulator();
    using var journal = new OperationJournal<Device.Station, Device.Release, Device.Dispense>(
        "station-1", transition.Initial);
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

- `Operation` に渡す遷移は受理時に必ず1件のコマンドを提案します。`Operation` が同じ判断を同期・非同期・探索で使います。件数が違えば記録・送信前に例外になります。注文編集と報告は同じ結果の再適用を許す `SameOutcome`、払出しと加算は2回の物理的な書き込みも禁じる `AtMostOnce` を使います。
- `Execute` と `ExecuteAsync` に同じ論理依頼の ID、元の版、入力を渡します。拒否なら `Rejected` で新規記録と送信はありません。受理すれば対象ごとに1件だけ未解決の計画を保存し、送信します。保存は同期、受け手は同期または非同期です。1回の呼び出しで試す送信は最大1回です。
- `Resume` と `ResumeAsync` は同じ ID の計画を再利用します。判断の再計算はありません。自動処理では受け手の `Confirmed` と完了記録の保存後に `Completed` となり、現在値と版が進みます。`Resume("A")` は A の当時の結果です。8 → 5 → 2 と進んだ後、A の結果は 5、`runner.Current.State` は 2 です。
- `Conflict` は版や同一 ID の内容、定義、相手の宣言などが一致しない場合、`NotFound` は依頼が見つからない場合です。いずれも `Busy` と同様に `HasState` が偽です。未送信と決めつけず、保存先と現在値を確認してください。
- 取消しや例外は呼び出し側に伝わります。呼出し時点で取消済みなら記録しません。処理開始後は送信前の取消でも依頼が残る場合があり、送信後は実行済みの可能性があります。同じ ID と最新の記録で確認します。相手から確定応答が返った後の取消しで成功を隠しません。`NeedsReview` は自動復旧の終点です。新しい ID でのやり直しを止め、外部で照合します。照合手順は下のファイルの例で示します。

### 前提と保証を照合する

`release.Analyze(device.Contract)` で、相手の自己申告と要件を比較できます。再送判断までの上限を W、各判断から相手が操作を確定するまでの最大時間を D、初回適用からキーを保持する時間を R とすると、全期間を覆う条件は **R > W + D** です。期限ちょうどでキーが失効するため、`RequiredRetention` は表現可能なら W + D + 1 tick を返します。D にはローカルの停止、初回記録、通信も含みます。

- 既定は安全な範囲でだけ再送します。`CanReplay` は実際の経過時間 E について 0 ≤ E ≤ W かつ E < R − D を検査します。未申告の保持期間や遅延上限では重複排除に頼りません。`Idempotent` は遅延した上書きや二次的影響まで無害な場合に限り、`SameOutcome` で使えます。
- `CoversWindow` は設定した期間全体で安全に再送できるかを示す真偽値です。`CompletionSupported` は期限内にホストが再開し、正常な送受信と永続化ができるという追加の仮定を含む判定です。`Bind(..., requireAutomaticCompletion: true)` は条件不足なら送信前に `Limitation` の理由で拒否します。この例の24時間の装置では拒否します。実装が宣言通り動くことや、復旧時刻を証明する機能はありません。
- `OperationJournal` の既定はメモリ上です。組み込みのファイル以外の保存先を使う場合は、記録を不可分に永続化してから返す `append` と、同じ初期値からの全履歴 `history` が必要です。書き込み例外後は利用を禁止し、正本から再構築します。[再起動テスト](https://github.com/Immutive/Immutive/tree/main/products/StateMachines/tests/RestartV2) は書き込みの間でプロセスを終了します。途中で壊れた媒体や実機の電源断は対象外です。
- 対象ごとに全プロセスを通じて1つの所有者だけが同じログを使います。複数ランナーは同じジャーナルを共有します。ログを途中で切らず、ID を再利用せず、状態・入力・作用は永続化前後で値の等価性を保ちます。規則、機器や保存形式の変更時は定義 ID を変え、以前の未完了分を元の定義で解決します。履歴使用量は依頼数に比例します。
- 同一キーと効果を相手が原子的に記録し、1回の呼び出しに隠れた重複送信がなく、再起動をまたいで経過時間を過小評価しないことが必要です。負の経過時間は拒否しますが、`TimeProvider.System` だけでは時計のずれを防げません。安全装置や作業直前の物理的なガードは受け手が別途保証します。
- 既定の `transition.AsOperation("v1")` は `AtMostOnce` を要求し、応答消失後の自動再送を許可しません。条件を指定した場合は `LastSafeRetry` が最初の記録に使った時刻からの再送可能な最大経過時間です。値がなければ照合が必要です。

## ファイルから再開し、要確認の依頼を解決する

[この例](samples/Local/Program.cs) では在庫8の装置が3個を払い出し、返事だけが消えます。ホストはファイルを開き直し、送信を止めて装置の独立した記録を照会します。確認後に別の1個を払い出します。装置はメモリ上のシミュレーターです。

```csharp
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<int, int, int>;
using static Immutive.StateMachines.Decision;

var transition = new Transition<int, int, int>(8, (stock, count) => count > 0
    ? Accept(stock - count, count)
    : Reject("Use a positive quantity."), stock => stock >= 0);
var release = transition.AsOperation("release/v1");

var device = new SimulatedDevice();
var folder = Directory.CreateTempSubdirectory();
var path = Path.Combine(folder.FullName, "station.log");
try
{
    using (var journal = Journal.CreateFile(path, "station", transition.Initial))
    {
        var app = release.Bind(journal, device);
        Console.WriteLine(app.Execute("A", 0, 3).Status);
    }

    // The device has its own records and survives closing the host.
    using (var journal = Journal.OpenFile(path, "station", transition.Initial))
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
- 外部記録の真正性、依頼の内容、遅延到着の影響はアプリ側で検証します。未実行の確定には、将来届いても相手が適用しない保証が必要です。検索結果が空、応答がない、時間が経過したというだけでは保留を続けます。[別プロセスでの検査](https://github.com/Immutive/Immutive/tree/main/products/StateMachines/tests/Disk) では装置が当該キーを拒否する記録を先に作ります。
- `CreateFile` は新規作成専用、`OpenFile` は既存の正本専用です。対象・モデルの型とアセンブリ・初期値の一致が必要です。開けないときにファイルを作り直すと重複の危険があります。例の一時ファイル削除はデモ専用です。実際は対象ごとに同じ保護されたパスを維持し、処理終了後に `Dispose` します。
- ローカルファイルは平文です。1レコードは厳密な JSON で最大16 MiB、書き込み前に値が往復できるか検査します。等価性に業務上重要な全情報を含め、根拠の参照に秘密を入れないでください。各記録と再オープン時に `Flush(true)` を実行します。ファイルの排他に従う単独所有者、ディレクトリの永続性、ストレージの同期保証が前提です。
- 途中で切れたレコード、チェックサム不一致、不正な順序は停止し、切り詰めません。SHA-256 では完全な末尾レコードの削除、古いコピーへの巻き戻し、意図的な書換えを防げません。検査では版2に進んだ後でも、版1までの完全なコピーを正常に開けます。正本を確立できなければ停止を続けます。実機の電源断や複数ホストの排他は検証外です。

## 全履歴を読まずに再開する

注文の明細数量を A で2から3に、B で再び2に戻します。A の照会結果は注文の改訂5、最新は改訂6です。改訂5の古いコピーを、最新の照合用ファイルと組み合わせて開くと停止します。[業務判断](samples/Operations/Business.cs) を同じプロジェクトに入れてください。

Linux とシステムの SQLite 3.37 以降（`libsqlite3.so.0`）を使う例です。**業務データと照合用ファイルの両方を元に戻せる環境では、巻き戻しを防げません。** 例では一時フォルダーを使い、装置や実際の注文は操作しません。

```csharp
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Operations;
using Journal = Immutive.StateMachines.Recovery.OperationJournal<Operations.Edit.Order, Operations.Edit.Change, Operations.Edit.SaveOrder>;

var initial = new Edit.Order(4, 50, new(5, new(2, 10), new(1, 5)));
var edit = new Operation<Edit.Order, Edit.Change, Edit.SaveOrder>(
    new(initial, Edit.Decide), "edit/v1");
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

東西の倉庫に別々の在庫があります。[実行例](samples/Group/Program.cs) では、注文17の西の出荷だけ応答を失います。再起動後、東は注文18を処理できます。西では注文18を保留し、注文17を再送せずに出荷記録を確認します。外部の出荷記録は、ここでは開き直しても残るメモリ上の模擬データです。

```csharp
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;
using Group = Immutive.StateMachines.Recovery.IndependentGroup<int, int, int>;
using static Immutive.StateMachines.Decision;

var stock = new Dictionary<string, int> { ["East"] = 8, ["West"] = 5 };
var release = new Operation<int, int, int>(
    new(0, (s, qty) => qty > 0
        ? Accept(s - qty, qty)
        : Reject("Positive quantity required"), s => s >= 0),
    "release/v1");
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

[独立した2台の例](samples/Independent/Program.cs) では対象ごとにジャーナルを分け、`Task.WhenEach` で終了順に結果を読みます。西が止まっても東の2件を確定できます。同期受信側の既定の `ApplyAsync` はその場で `Apply` を呼びます。実際に待機する通信は非同期で実装し、同時実行数を制限してください。`CancellationTokenSource` の期限は協調的な停止要求です。実行中の機器を停止したり、発生した効果を取り消したりする保証はありません。

## 反例から再実行できるテストを作る

`Immutive.StateMachines.Testing.ReplayExplorer.Explore` は、業務判断、申告された契約、模擬した実際の動作を使い、短い操作列から試します。毎回ログから作り直し、実行中に B を受け付けないことも照合します。[呼び出し例](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/Integration/Search.cs) と [生成された回帰テスト](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/Generated/ReplayRegression.cs) をソースツリーで確認できます。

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
        ? Decision.Accept(count + delta)
        : Decision.Reject("Use +1 or -1.");
}
```

```text
3
```

## 検証と性能

ソースツリーの `products/StateMachines` で [verify.py](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/verify.py) を実行します。必要な環境は 上記の SDK と Python 3.10 以降です。ソースからの検証、ローカル版の検証、再計測ができます。4行目は任意で、Z3 と Immutive リポジトリの解析器を使います。

```sh
python3 -B verify.py
python3 -B verify.py --package packages/Immutive.StateMachines.1.0.0-rc.1.nupkg
python3 -B verify.py --measure artifacts/measurements
python3 -B verify.py --z3 z3 --repo /path/to/Immutive
```

パッケージから新しいプロジェクトを作り、復元した DLL、日英の使用例、型の誤り、復旧、取消と生成した回帰テストを照合します。Linux ではこのページの7プログラムと SQLite の障害試験も実行します。

- [更新の検査](https://github.com/Immutive/Immutive/tree/main/products/StateMachines/tests/Upgrade) では、旧版で確定した2件と応答を失った1件を読み、過去の応答と最新値を区別します。信頼できる [β版のソース](https://github.com/Immutive/Immutive/tree/36fef220bc986afcd274f8f60bd410b9677cb7a570a7b6a339c50de3b1a60773/products/StateMachines) を別の場所で同様に pack し、`python3 -B verify.py --upgrade-from /path/to/Immutive.StateMachines.0.1.0-beta.1.nupkg` を実行すると、旧版で書き、移行して再ビルドしたアプリで読みます。0.1.0-rc.3 と 0.1.0-rc.4 のパッケージも指定できます。DLL だけの差し替えには対応しません。Linux では索引版も検査します。[実運用での更新条件](API.ja.md#更新前の確認) を確認してください。
- [業務別の検査](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/Workflows/Checks.cs) は、全4例で出力直後に子プロセスを強制終了し、同じ依頼の出力を照合して再開します。生産機器や物理的な電源断は未検証です。
- [受付と再送](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/Assumptions/README.ja.md) は独立に定義した10,000通りの操作列と1,008件の時間条件を照合します。[Z3 による検査](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/analysis/Proof/README.ja.md) は到着順と遅延の数式モデルを扱い、実行時の504判定とも比較します。
- [コンパイル時の検査](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/analysis/Static/README.ja.md) では Immutability と Purity で可変参照と時計依存を検出できます。外部 DLL の型付き判断の純粋性は未確認です。生成は検出した反例の回帰テストに限定しています。
- [性能比較と採否](PERFORMANCE.ja.md) で、手書きと同じ検査をしたときの費用、記録形式の選び方と測定の限界を確認できます。

この開発版は .NET 10 の単独所有アプリ向けです。分散合意、複数の作用の一括保証、永続ログの自動破棄、保存形式の自動移行には対応しません。安定版への更新時も、元の版で未決の処理を解決してから移行を検証してください。
