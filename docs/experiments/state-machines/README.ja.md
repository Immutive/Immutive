# Immutive.StateMachines

[English](README.md) · .NET 10 · 0.1.0-alpha.3 · ローカル試用版

普通の C# で判断を一度定義し、外部操作の応答が消えても、再送できる条件を確認してから復旧できます。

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

.NET 10 SDK を使います。ZIP を展開したディレクトリで次を実行してください。[ソースだけを取得した場合](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines) は先に `dotnet pack src/Immutive.StateMachines -c Release` で `packages` にパッケージを作ります。

```sh
dotnet run --project samples/Counter -c Release
dotnet run --project samples/Operations -c Release
dotnet run --project samples/Recovery -c Release
dotnet run --project samples/Local -c Release
```

最初の実行結果は上の4行です。次のプログラムでは、注文の明細編集、装置への払出し依頼、データの取込み、レポートの発行を試します。各例は通常時と応答喪失時の状態、拒否時の無送信、同じ依頼の再提出を検査します。4業務とも同じ `ReconcileFromFile` で外部の記録を照合し、再オープン後も送信が1回であることを確かめます。

既存の .NET 10 プロジェクトでは、`/path/to/packages` を nupkg のあるディレクトリの絶対パスに置き換えます。今後の新規復元でもそのフォルダーを NuGet のソースに含めてください。パッケージに外部依存はありません。

```sh
dotnet add package Immutive.StateMachines --version 0.1.0-alpha.3 --source /path/to/packages
```

## 装置が応答しなくなったとき

装置が8個から3個を払い出した後、応答が届かない例です。記録の保持期限は24時間です。23時間後なら再送し、24時間後と48時間後は停止します。実機は使いません。[業務判断 Device.Decide](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/samples/Operations/Business.cs) は閉じたガードと数量を確認して、次の在庫と払出し依頼を返します。このファイルを同じプロジェクトに置いて実行できます。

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
- `OperationJournal` の既定はメモリ上です。組み込みのファイル以外の保存先を使う場合は、記録を不可分に永続化してから返す `append` と、同じ初期値からの全履歴 `history` が必要です。書き込み例外後は利用を禁止し、正本から再構築します。[再起動テスト](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/tests/RestartV2) は書き込みの間でプロセスを終了します。途中で壊れた媒体や実機の電源断は対象外です。
- 対象ごとに全プロセスを通じて1つの所有者だけが同じログを使います。複数ランナーは同じジャーナルを共有します。ログを途中で切らず、ID を再利用せず、状態・入力・作用は永続化前後で値の等価性を保ちます。規則、機器や保存形式の変更時は定義 ID を変え、以前の未完了分を元の定義で解決します。履歴使用量は依頼数に比例します。
- 同一キーと効果を相手が原子的に記録し、1回の呼び出しに隠れた重複送信がなく、再起動をまたいで経過時間を過小評価しないことが必要です。負の経過時間は拒否しますが、`TimeProvider.System` だけでは時計のずれを防げません。安全装置や作業直前の物理的なガードは受け手が別途保証します。
- [α1](https://github.com/Immutive/Immutive/blob/7189f3bdceba3ec8fb9c8347755c273cf1dd4498f30525b8610c875ac2fcb965/docs/experiments/state-machines/README.ja.md) の `DurableMachine` は依頼ごとの比較用に残しました。期限、対象ごとの受付、現在値の管理には `Operation` を使ってください。

## ファイルから再開し、要確認の依頼を解決する

[この例](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/samples/Local/Program.cs) では在庫8の装置が3個を払い出し、返事だけが消えます。ホストはファイルを開き直し、送信を止めて装置の独立した記録を照会します。確認後に別の1個を払い出します。装置はメモリ上のシミュレーターです。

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
- 外部記録の真正性、依頼の内容、遅延到着の影響はアプリ側で検証します。未実行の確定には、将来届いても相手が適用しない保証が必要です。検索結果が空、応答がない、時間が経過したというだけでは保留を続けます。[別プロセスでの検査](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/tests/Disk) では装置が当該キーを拒否する記録を先に作ります。
- `CreateFile` は新規作成専用、`OpenFile` は既存の正本専用です。対象・モデルの型とアセンブリ・初期値の一致が必要です。開けないときにファイルを作り直すと重複の危険があります。例の一時ファイル削除はデモ専用です。実際は対象ごとに同じ保護されたパスを維持し、処理終了後に `Dispose` します。
- ローカルファイルは平文です。1レコードは厳密な JSON で最大16 MiB、書き込み前に値が往復できるか検査します。等価性に業務上重要な全情報を含め、根拠の参照に秘密を入れないでください。各記録と再オープン時に `Flush(true)` を実行します。ファイルの排他に従う単独所有者、ディレクトリの永続性、ストレージの同期保証が前提です。
- 途中で切れたレコード、チェックサム不一致、不正な順序は停止し、切り詰めません。SHA-256 では完全な末尾レコードの削除、古いコピーへの巻き戻し、意図的な書換えを防げません。検査では版2に進んだ後でも、版1までの完全なコピーを正常に開けます。正本を確立できなければ停止を続けます。実機の電源断や複数ホストの排他は検証外です。

## 反例から再実行できるテストを作る

`Immutive.StateMachines.Testing.ReplayExplorer.Explore` は、業務判断、申告された契約、模擬した実際の動作を使い、短い操作列から試します。毎回ログから作り直し、実行中に B を受け付けないことも照合します。[呼び出し例](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/tests/Integration/Search.cs) と [生成された回帰テスト](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/tests/Generated/ReplayRegression.cs) を同梱しました。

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
python3 -B verify.py --package packages/Immutive.StateMachines.0.1.0-alpha.3.nupkg
python3 -B verify.py --measure artifacts/measurements
python3 -B verify.py --z3 z3 --repo /path/to/Immutive
```

新しい復元先で nupkg と実行時の DLL を照合し、日英4例、コンパイルエラー、取消しや例外、ログの再構築、回帰テストの再生成と実行を検査します。ファイル版はプロセス強制終了2回と再オープン10回、従来のコールバック版はプロセス強制終了10回と新規起動30回、α1 は終了3回と新規起動6回を含みます。

- [形式検査](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/analysis/Proof/README.ja.md) は遅延と到着順を記号的に扱い、Z3 4.13.3 で時間条件を検査しました。C# で出力した504件が独立の判定と一致しました。任意の C# や実機の証明はしていません。
- [静的検査](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/analysis/Static/README.ja.md) で4件の時計依存と5件の可変参照を検出しました。型付きの4関数は Purity で戻り値が未確認です。検査用の値タプルへの置換は271例で結果が一致しても、元の型の証明にはなりません。

### 手書きとの比較

[800組の記録](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/evidence) は Linux x64、Xeon Platinum 8370C、SDK 10.0.405、ランタイム 10.0.16、Release、階層型コンパイル無効、論理 CPU 1つで取得しました。5プロセス、各4組の予熱後、手書きと API の順番を交互にして各16組を測定しました。時間は1件あたり ns の中央値、倍率は各組で計算した比の中央値です。

| 条件 | 手書き | API | 倍率 |
| --- | ---: | ---: | ---: |
| ラムダ・成功 | 2.95 | 13.23 | 4.56× |
| ラムダ・拒否混在 | 3.29 | 13.18 | 4.09× |
| 値型・成功 | 3.12 | 3.54 | 1.08× |
| 値型・拒否混在 | 3.59 | 4.04 | 1.13× |
| α1 通常 | 87.54 | 111.13 | 1.24× |
| α1 復旧 | 103.44 | 139.00 | 1.37× |
| α3 初期化 | 69.31 | 156.71 | 2.08× |
| α3 同期 | 405.52 | 384.58 | 0.95× |
| α3 復旧 | 566.01 | 585.44 | 1.04× |
| α3 非同期・即時完了 | 446.88 | 431.56 | 0.96× |

- ローカル100万件と α1 の単一枠5万件は計測スレッドで追加割当なし。α3 は32対象に各192依頼を順次実行し、両者とも受付履歴と受け手の記録を保持します。復旧は初回の応答を失ってすぐに再送します。6,144件で手書き 2,085,120 B、α3 は 934,400 B。初期化だけは1対象あたり約87 ns と120 B 多く、時間比1.10以下かつ追加割当なしの目安は一部で未達です。
- [別の比較](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/study/README.ja.md) では定義を共有し、1対象に64件を実行しました。実際に中断して再開する非同期は α2 約809 ns、α3 約592 ns、α3 用手書き約640 ns。1件だけのときは α3 の割当が手書きより40 B 多くなりました。通信やスケジューラーの待ち時間は除いています。
- [各試作の測定](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/evidence/iterations) では、メモリに読み込んだ長さ既知の配列から1,024件の確定済み ID を復元するときの索引等の推定保持量が α2 で286,152 B、全記録を索引に持つ試作で332,504 B、未解決の計画だけを残すと116,480 B、件数に応じて容量を確保した[最終版](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/evidence/study/summary.csv)で66,693 B でした。元配列と共有キーは含みません。手書きは各版の完全な記録を索引に持つ専用実装です。
- [手書き側も圧縮した比較](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/evidence/study-compact/summary.csv) では、カウンター専用に確定 ID ごとの記録を元の版・入力・結果だけに絞りました。定義共有、64件の同期で手書き242 ns、α3 は322 ns（1.30倍、追加60 B/件）、中断ありで523 ns と559 ns（1.12倍、追加84 B/件）です。1,024件の復元では手書きの推定保持量は40,065 B。汎用版は規則ごとの前提や照合の根拠も区別します。反復する処理では定義を共有し、短い計算だけなら `Step` の費用で判断してください。
- [ファイル計測](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/evidence/disk-cost.csv) は別に5回測りました。整数128件で新規作成1.33 ms、1件の確定1.09 ms（同期書き込み2回）、約101 KB の再オープン2.65 ms が中央値です。ファイルは件数を先に読まず順に処理します。環境依存の値です。速度比較には実機やネットワークの時間を含みません。
- [反例探索](https://github.com/Immutive/Immutive/tree/spike/439-practical-recovery/docs/experiments/state-machines/evidence/search.txt)、Z3、解析器は通常実行では呼びません。α 版の API と保存形式に互換性の保証はありません。
