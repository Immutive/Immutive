# Immutive.Updates

[English](README.md) · [#289](https://github.com/Immutive/Immutive/issues/289) · [実験結果](COMPACT.ja.md)

宣言した項目から実行時に変更箇所を選べます。変更した子から親まで一度ずつ検証し、複数行をキーでまとめて更新できます。.NET 10 と Immutive.Invariants 1.0.0 向けのローカルな実験版です。生成器は .NET 10 SDK のコンパイラで動作します。

## 試す

Python 3.10 以上と .NET SDK 10.0.405（同じ機能帯の後続パッチ可）を用意します。このディレクトリで初回だけ [Invariants 1.0.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.0.0) を取得し、SHA-256 を照合してから実験用パッケージを作成します。試作の名前と版は仮のものです。

```sh
python3 verify.py --fetch
dotnet run --project samples/Orders -c Release
```

オフラインでは事前に公式の `Immutive.Invariants.1.0.0.nupkg` を `packages/` に置き、`--fetch` を省きます。ハッシュは [verify.py](verify.py) に固定しています。

注文の 1 行が拒否されると全行の原本が残ります。数量を直して再度確定します。`10 Quantity InStock` と `Committed 9 units` が順に表示されます。

## 編集できる項目を宣言する

検証済みの Line に Quantity.Units と null 許容の Note がある例です。モデルと同じコンパイルに部分構造体を加えます。[定義と実行例](samples/Orders/Program.cs) を参照してください。

```csharp
using Immutive.Updates;

public partial struct LineChanges
{
    [GenerateUpdates]
    public static (int Units, string? Note) Read(Line row)
        => (row.Quantity.Units, row.Note);
}
```

## 変更を適用する

検証済みの line に対する操作です。

```csharp
LineChanges edit = default;
edit.SetUnits(5);
edit.SetNote(null);
if (edit.TryApply(line, out var updated, out var failure))
    line = updated;
```

初期状態は全項目が未指定です。Set でゼロや null も指定でき、Clear で未指定に戻せます。Has で指定の有無、Get で変更値または原本の値を取得します。生成コードが変更した子から親まで既存のファクトリを呼びます。最初に失敗したファクトリの全違反と相対経路を返します。原本には検証済みで null でない値を渡してください。

## 複数行を変更する

整数の Id を持つ検証済みの明細が ImmutableArray に入っている例です。LineChanges の名前空間を using すると、生成されたキー付きの拡張メソッドを使えます。

```csharp
var edits = new UpdateBatch<int, Line, LineChanges>(row => row.Id);
edits.SetUnits(10, 5);
edits.SetNote(10, null);
edits.SetUnits(20, 3);
var preview = edits.Check(lines);
if (edits.TryApply(lines, out var candidate, out var problems)
    && candidate.Sum(row => row.Quantity.Units) <= 10)
{
    lines = candidate;
    edits.Clear();
}
```

各 setter はそのキーの指定した項目だけを変更します。`ClearUnits(10)` は数量の指定を取り消し、`Remove(10)` は行の変更を破棄します。`TryGet(key, out var edit)` は構造体のコピーを取り出し、`Set(key, edit)` は行の変更一式を置き換えます。`Check` では配列のコピーを作らず各行を検証します。`TryApply` は失敗時に原本の配列を返します。いずれも下書きは保持します。Invalid はファクトリでの失敗で、相対経路と違反を含みます。MissingKey、DuplicateKey、KeyChanged は対象の欠落、重複、キー変更です。指定されたキーについてだけ、指定された比較器で照合します。

## 別の下書きでも行の位置を使う

同じ注文の原本を繰り返し検査するときは、行の検索結果を共有できます。各リクエストで新しいバッチを作る例です。

```csharp
var index = new RowIndex<int, Line>(row => row.Id);
var first = index.CreateBatch<LineChanges>();
first.SetUnits(10, 5);
var initialErrors = first.Check(lines);

var second = index.CreateBatch<LineChanges>();
second.SetNote(20, null);
var revisedErrors = second.Check(lines);
index.Clear();
```

最初の検査で全行のキーと位置を記録します。2 回目は明細 20 の備考だけを検査します。明細 10 の変更は引き継ぎません。同じ原本の別の行にも索引を使えます。配列が変わると自動で再構築します。入力のたびに下書き全体を渡す必要があります。

同じ親・版ごとに索引を分け、単一スレッドで使います。バッチの `Clear()` は自分の下書きだけを消します。共有索引が保持する配列を解放するには `index.Clear()` を呼ぶか索引ごと破棄します。キーの重複は変更対象だけがエラーになります。初回構築と保持メモリが必要です。版の一致と親の制約は引き続きアプリが検証します。

## 行の差分で親の合計を検査する

[注文](samples/Orders/Program.cs) の数量を 10 個までとする例です。変更可能な項目の組み合わせにかかわらず、数量を指定した行の差を計算する規則をひとつ定義します。

```csharp
internal struct UnitsTotal(long value) : IChangeFold<Line, LineChanges>
{
    public long Value = value;

    public void Add(Line original, LineChanges edit)
    {
        if (edit.HasUnits)
            Value += (long)edit.GetUnits(original) - original.Quantity.Units;
    }
}
```

検証済みの原本から同じ版の合計を一度求めます。上の `index` で新しい下書きを作り、行と親の条件が両方成立した場合だけ原本と合計を一緒に更新します。

```csharp
var total = new UnitsTotal(lines.Sum(line => (long)line.Quantity.Units));
var pending = index.CreateBatch<LineChanges>();
pending.SetUnits(10, 5);
pending.SetUnits(20, 3);

if (pending.TryFold(lines, total, out var nextTotal)
    && nextTotal.Value <= 10
    && pending.TryApply(lines, out var nextLines, out var violations))
{
    lines = nextLines;
    total = nextTotal;
    pending.Clear();
}
```

`TryFold` は同じキーへの上書きをまとめ、最終的な変更を各行 1 回だけ集計します。キーの欠落・重複で `false` を返すときの出力は初期値です。**集計に成功しても、変更値の検証は必要です。** 集計用の構造体は自分の値だけを変更し、外部状態やバッチを書き換えないでください。訂正先が必要な画面では親が違反していても `Check` で行の診断を集めます。

個別に処理する場合は `foreach (var (original, edit) in pending.ReadChanges(lines))` を使えます。キーを一意に解決できない場合は `original` が null になります。読み終える前に同じバッチを変更・再評価すると列挙は無効になります。

## 親の上限を超える子を探す

[作業計画](samples/Planning/Plan.cs) の組立班では作業が 10、25、35 分に終わります。終業を 32 分に変更したとき、終業を超える作業だけを取得します。サンプルの `Demo` 名前空間内での例です。

```csharp
var jobs = Plan.Sample().Teams[0].Jobs;
var ends = new UpperBoundIndex<Job, int>(jobs, job => job.Window.End);
int closing = 32;
foreach (int position in ends.Above(jobs, closing))
    Console.WriteLine(jobs[position].Name);
```

「仕上げ」が出力されます。上限と同じ値は含みません。初回に子の値と元の配列の位置を一緒に並べておくと、以後は上限を変えても全作業の値を取り直さずに済みます。索引は原本を保持します。比較順が変わらない不変な値を使い、異なる配列には別の索引を作成してください。

`Above` が返す `ReadOnlySpan<int>` は原本の位置の集合です。順序は未指定です。子の終了も同時に変更する場合は下書きの新しい終了で該当する位置を追加・除外します。`ReadChanges` の列挙子を `MoveNext()` で進めると、`SourceIndex` からその位置を取得できます。対象が欠落・重複した場合は null です。[親子の同時編集の実装](samples/Planning/ParentRules.cs) では最後に原本順で違反を返します。

## C# の規則から構造差分の検証を生成する

[作業計画の規則](samples/Derived/Rules.cs) を定義したクラスに `[Derive]` を付けます。対応する規則は、各班の合計の上限と、全作業に共通の上限です。

```csharp
[Derive]
internal static partial class Rules
{
    public static bool Capacity(Plan p) =>
        p.Teams.All(t => t.Jobs.Sum(j => (long)j.Workers) <= t.Limit);

    public static bool Closing(Plan p) =>
        p.Teams.All(t => t.Jobs.All(j => j.End <= p.Close));
}
```

`Demo.Structural` の `Plan` は 2 階層の `Shared<T>` を持ちます。版を比較するときは変更位置の一覧を渡す必要がありません。

```csharp
var before = Rules.Capture(plan);
var next = plan with { Close = 32 };
var candidate = before.Update(next);
if (!candidate.Valid)
    candidate.Report(ref sink); // ISink で違反行と合計を受け取る
```

検査後に `dotnet run --project samples/Planning -c Release -- --Validation=Derived --urls http://localhost:5104` で起動します。終業を 32 分にすると 2 行に違反が出ます。両方の終了も 32 分に直すと確定できます。`Derived` は編集位置が分かる少数の下書きを直接照合し、`DerivedTree` は毎回候補の木を作ります。

この生成器は作業計画のプロジェクトから参照する試作です。ローカルの Updates パッケージに同梱していません。[対応する式・安全に使える条件・手書きとの比較](DERIVE.ja.md) を確認してください。

## 保持メモリを減らす

同じ 2 式を使い、集計を班単位で保持するには `CaptureCompact` を選びます。

```csharp
var before = Rules.CaptureCompact(plan);
var candidate = before.Update(plan with { Close = 32 });
if (!candidate.Valid)
    candidate.Report(ref sink);
```

元の共有木への参照と、班ごとの合計・最大値・最大値の件数を保持します。最後の最大値を取り消すと、次の最大値を探すためその班を読み直します。違反位置は現在の版から取得します。

グリッドで試すときは起動引数を `--Validation=Compact` にします。こちらは既存の配列を使う専用の実装です。最初に人数だけを編集すると、その班の合計だけを求めます。終業を初めて早めると、32 班・32 作業ごとの索引を作ります。原本の違反行が変わらない終業時刻の範囲では、行の位置を再利用してから下書きの訂正を反映します。[メモリ・初回構築・再入力の比較と追試手順](COMPACT.ja.md) を参照してください。

## 導入方法

検査後、`packages/` の 2 個のパッケージをローカルで使用できます。この実験の場所が `../immutive-updates` の場合、別の .NET 10 モデルプロジェクトから次を実行します。再度復元する際にも、このフォルダーを NuGet のパッケージソースに含めてください。

```sh
dotnet package add Immutive.Updates --version 0.1.0-alpha.4 --source ../immutive-updates/packages
```

この実験のディレクトリで `dotnet run --project samples/Planning -c Release -- --urls http://localhost:5104` を実行し、http://localhost:5104 を開きます。先頭 2 行で人数を 1 人移す、班の上限をどちらかの行から変更する、終業を超える終了時刻を入力して終業も変更する、といった操作を試せます。変換に失敗した文字列も保持します。保存先はメモリだけで、版が違う場合は確定を拒否します。

## 保証範囲と制約

- 最上位の書き換え可能な partial struct に、属性を付けた静的な式形式のメソッドを一つ定義します。プロパティの経路か、複数の経路のタプルを返します。タプル要素名が API の名前を決めます。単項目の場合はメソッド名を使います。64 列を超えると複数のマスクを使います。重複・親子の重なり・暗黙の型変更・途中の null 許容モデルは拒否します。末端の null 許容項目は丸ごと置換でき、明示的な null も指定できます。
- ルートと途中のモデルには同じコンパイル内の sealed な Invariants モデルを使用します。検証済みの非 null の値、決定的な規則、不変な行キーを前提とします。集合全体の規則、訂正する欄、文字列の変換や版の照合はアプリが担当します。[PlanRules](samples/Planning/Plan.cs) と [GridDraft](samples/Planning/GridDraft.cs) がその例です。任意の C# の依存関係は自動推論しません。
- バッチは単一スレッドで使用します。同じ配列・対象の再検査は位置を再利用します。単独のバッチは対象キーの追加や原本の差し替えで再走査し、Clear で参照中の原本を解放できます。ImmutableArray の変更成功時は配列の中身を 1 回コピーし、未変更の要素を共有します。追加・削除・キー変更・自動マージ・永続化は対象外です。別の版へ再適用する前に競合を確認してください。
- UPD001〜003 は構造体・メソッドの形・宣言数、UPD004〜005 は経路・モデル、UPD006〜008 は対象の重複・型不一致・生成名の衝突を指摘します。

## 再現方法

Python 3.10 以上と .NET 10 SDK で `python3 verify.py` を実行すると、パッケージを作り直し、独立したキャッシュで正常例とコンパイル拒否例を検査します。`--no-pack` は前回作成したパッケージの検査、`--jit` は逆アセンブルの比較を追加します。任意の画面検査 `python3 tests/grid_ui.py` には Python 版 Playwright と Chromium が必要です。[前回の測定](RESULTS.ja.md) と [位置の再利用の検証](INDEX.ja.md) に比較範囲を示します。

[作業計画のサンプル](samples/Planning/Program.cs) では、起動引数の末尾に `--RowIndex=true` を追加すると班ごとの索引を使います。既定では再走査します。検査後に `python3 tests/grid_latency.py` を実行すると、各班 96 行で入力イベントから検証メッセージが表示用の DOM に反映されるまでを比べます。画面の検査と同じ依存が必要です。

作業計画の起動時に `--Validation=Delta` を追加すると、行の索引と班別の合計を使います。`--Validation=Hand` は同じ入力と索引を使う手書きの差分計算です。`python3 tests/grid_latency.py --delta` で索引のみ・差分・手書きを比較できます。[差分検証の結果と全件検査が必要な条件](DELTA.ja.md) を参照してください。

終業の変更を試すときは起動引数に `--Validation=Parent` を追加します。`--Validation=ParentHand` は終了時刻に特化した手書き版です。終業を 32 分にして 2 班の最後の作業の終了を両方とも 32 分に訂正すると、一度に確定できます。[対象の絞り込みと計測](PARENT.ja.md) に適用条件と検査手順を示します。
