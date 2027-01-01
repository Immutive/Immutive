# Immutive.Invariants

[English](README.md)

条件を満たすデータだけでモデルを作ります。

たとえば「終了日は開始日以降」と決めれば、開始日が 6 月 10 日、終了日が 6 月 9 日の予約は作れません。

予約の作成に成功したら、返された値を保存や後続の処理に使います。設定の読み込み時に可変オブジェクトを検査するだけなら、既存の `IValidateOptions<T>` などで条件を直接判定できます。`TryCreate` は成功時に新しい値を作ります。その値を捨てて元の設定を使い続ける場合、後から変更された内容には再検証が必要です。

.NET 10 以降のモデル定義プロジェクトでこのパッケージを参照します。C# のソース生成器とアナライザーを同梱し、スキーマや UI に依存しません。

## モデルのプロジェクトに導入する

[GitHub Release 1.8.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.8.0) から `Immutive.Invariants.1.8.0.nupkg` をダウンロードします。自分で作る場合は、`products/StructuralView` で `dotnet pack src/Immutive.Invariants -c Release -o artifacts/packages` を実行し、以下の版番号を作成した版に合わせます。

**他のパッケージ、取得元の割り当て、中央バージョン管理を使わない新規プロジェクト。** プロジェクト直下の `./packages` にファイルを置き、プロジェクトで `dotnet package add Immutive.Invariants --version 1.8.0 --source ./packages` を実行します。この指定は今回だけ有効です。再復元には `dotnet restore --source ./packages` を使います。

**既存のプロジェクトや複数の取得元を使う場合。** 既存の取得元と割り当てを残します。`--source` でフォルダーを一つだけ指定すると、その復元では設定済みの取得元が使われず、他のパッケージを取得できない場合があります。

1. このパッケージだけを置く信頼できるフォルダーを用意します。ここではリポジトリの `NuGet.Config` と同じ階層の `./packages` にファイルを置き、`packageSources` に `<add key="invariants" value="./packages" />` を追加します。この節に `<clear />` があれば、その後に追加します。それより前の取得元は消去されます。
2. Package Source Mapping が有効なら、`packageSourceMapping` に `<packageSource key="invariants"><package pattern="Immutive.Invariants" /></packageSource>` を追加します。この節でも `<clear />` があれば、その後に追加します。両方で同じ未使用のキーを使います。この ID だけを割り当て、既存の依存は元の許可済みの取得元から復元します。中央管理で複数の取得元を使い、割り当てがない場合は `NU1507` が発生することがあります。その場合も割り当てを設定し、既存の直接・推移依存を含めて承認済みの取得元に対応付けます。ほかの取得元にも同じ ID が明示されている場合は、どこから復元するかを先に確認してください。
3. 中央バージョン管理を使う場合は、適用される `Directory.Packages.props` の `ItemGroup` に `<PackageVersion Include="Immutive.Invariants" Version="1.8.0" />`、モデルを定義する `.csproj` の `ItemGroup` にだけ `<PackageReference Include="Immutive.Invariants" />` を追加します。登録済みなら、その版に合うファイルを使います。中央管理を使わない場合は、モデルのプロジェクトに `<PackageReference Include="Immutive.Invariants" Version="1.8.0" />` だけを追加します。
4. モデルのプロジェクトで `--source` を付けずに `dotnet restore` を実行します。再復元に備え、ビルド環境にも同じフォルダーとファイルを用意します。`NU1100` に Package Source Mapping と表示されたら、対象フレームワークを変更する前に、表示された ID、取得元のキーとフォルダーを確認します。割り当てを直して再実行します。

## 生成されたファクトリを試す

[品質報告](https://immutive.github.io/Immutive/Invariants/ja/#quality)

対象の版を選ぶと検査範囲とビルド負担を確認できます。開発版の結果は配布版に適用しません。

終了は 20 分に固定し、開始だけを 10 分から 30 分に変えて、開始が終了を超えると検出できることを確かめます。

```csharp
using System;
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

[GenerateInvariantFactory]
public sealed partial class Window
{
    [Range(0, 60)]
    public int Start { get; }
    [Range(0, 60)]
    public int End { get; }

    [Invariant(nameof(Start), nameof(End), Code = "Order")]
    private static bool Ordered(int start, int end) => start <= end;
}

internal static class Program
{
    public static void Main()
    {
        var valid = Window.Create(10, 20);
        Console.WriteLine(valid.End);

        if (!Window.TryCreate(30, valid.End, out _, out var errors))
            Console.WriteLine(errors[0].Code);
    }
}
```

```text
20
Order
```

2 回目は開始が終了を超えるため、ファクトリが `Order` を返します。

今回の結果の各要素を 1 件と数えます。`Order` は違反 1 件で、`errors[0].Members` に `Start` と `End` が並びます。`Window.TryCreate(-1, 61, out _, out var ranges)` では、両項目に 1 件ずつ、計 2 件の `RangeAttribute` 違反が出ます。コードだけでも参照の一致でも、個々の違反を識別できません。

引数はプロパティの宣言順です。取り違えやすい場合は名前付き引数を使います。`TryCreate` は失敗時に false、null、判定可能な全違反のコードと対象名を返します。`Create` は同じ違反を含む `InvariantException` を送出します。部分更新も全項目をファクトリに渡します。規則は副作用を持たせず、範囲外の値でも例外を送出せずに判定してください。

**1.1.0** では、言語リソースを使わないファクトリが宣言ごとに不変の `Violation` と 1 件用の一覧を再利用できます。毎回、判定可能な規則を検証し、入力値や判定結果はキャッシュしません。違反が 2 件か 3 件なら、中間のリストを作らずにその呼び出し専用の一覧を返します。初回や複数の違反を返すときにはメモリを割り当てる場合があります。言語リソースを使う場合は従来どおり違反のたびに診断を作ります。

## 違反の文言を翻訳する

上の例で `Window` に `[GenerateInvariantFactory(ResourceType = typeof(Text))]` を指定します。ルート名前空間で `internal sealed class Text;` を宣言し、プロジェクト直下の `Text.resx` と `Text.ja.resx` に `Window_Order` を登録します。次の抜粋を `Main` の末尾に追加します。同じ違反を再判定せずに翻訳できます。

```csharp
foreach (var error in errors)
{
    Console.WriteLine(error.GetMessage(System.Globalization.CultureInfo.GetCultureInfo("en-US")));
    Console.WriteLine(error.GetMessage(System.Globalization.CultureInfo.GetCultureInfo("ja-JP")));
}
```

| キー | Text.resx | Text.ja.resx |
|---|---|---|
| `Window_Order` | End cannot be earlier than start. | 終了時刻を開始時刻以降にしてください。 |
| `Window_Start` | Start time | 開始時刻 |
| `Window_End` | End time | 終了時刻 |
| `Range` | {0} must be between {1} and {2}. | {0}は{1}～{2}の範囲で指定してください。 |
| `Window_Range` | {0} must be between {1} and {2} minutes. | {0}は{1}～{2}分で指定してください。 |
| `Window_Start_Range` | Choose a start time between {1} and {2} minutes. | 開始時刻は{1}～{2}分で指定してください。 |

既定の .resx で項目、モデル、共通の順に最初の空白でない文言のキーを選びます。翻訳は同じキーで登録します。未訳なら ResourceManager が同じキーで親言語、既定言語を検索します。

`Required` も同じ順に探します。どちらの書式も `{0}` は項目の表示名です。`Range` には下限 `{1}` と上限 `{2}` も渡ります。独自規則は 1 項目なら `Type_Member_Code` → `Type_Code` → `Code`、複数項目なら `Type_Code` → `Code` の順で探し、波括弧もそのまま表示します。文言が見つからない場合や書式に誤りがある場合は違反コードを返します。`Create` の失敗時は `InvariantException.Violations` の各要素で `GetMessage` を呼びます。

StructuralView ではモデルの `[StructureDisplayResource(typeof(Text))]` で Validation・Editing と同じリソースを使えます。両方の属性で指定する場合は同じリソース型にします。警告は Validation で定義します。

## 希望に最も近い受注可能な数量を探す

**1.1.0 以降で使えます。** 入手した `Immutive.Invariants.1.8.0.nupkg` か、上の手順でビルドしたファイルを使います。バージョンの集中管理やソースのマッピングがない新しいコンソールプロジェクトでは、ファイルを `./packages` に置いて `dotnet package add Immutive.Invariants --version 1.8.0 --source ./packages` を実行します。既存プロジェクトでは上の導入手順で版を `1.8.0` に読み替えます。コンソールプロジェクトの `Program.cs` を次のコードに置き換えてください。

希望は 41 個、在庫は 40 個、単価は 395 円、予算は 15,548 円です。3 個単位で販売します。受注時の判定と同じ規則を使い、受注画面で希望に最も近い数量を提案できます。

```csharp
using System;
using Immutive.Invariants;

var result = InvariantQuery.Scan(
    InvariantQuery.Integers(1, 100, nearestTo: 41),
    quantity => OrderLine.TryCreate(quantity, 40, 15_548, out var line, out _) ? line : null,
    maxChecks: 4, maxMatches: 1);

Console.WriteLine(result.IsFeasible switch
{
    true => $"Offer {result.Matches[0].Model.Quantity}",
    false => "No feasible quantity in this range",
    null => "More checks needed"
});

[GenerateInvariantFactory]
public sealed partial class OrderLine
{
    public int Quantity { get; }
    public int Stock { get; }
    public int BudgetYen { get; }

    [Invariant(nameof(Quantity), nameof(Stock), nameof(BudgetYen), Code = "OrderLimit")]
    private static bool CanFill(int quantity, int stock, int budgetYen) =>
        quantity > 0 && quantity <= stock && quantity % 3 == 0 && quantity * 395L <= budgetYen;
}
```

結果は `Offer 39` です。41、40、42、39 の順に判定し、13 パック分の 15,405 円で条件を満たします。`Matches` の各要素には、元の入力 `Input` と生成した `Model` が入ります。ファクトリが null を返した入力は除外します。`maxMatches: 1` では最初の 1 件を採用するため、入力の順序が候補の優先順位になります。

| この例での設定 | CheckedCount | IsComplete | IsFeasible |
|---|---:|---|---|
| 最大 4 件を判定し、1 件を採用 | 4 | false | true |
| 最大 3 件を判定し、1 件を採用 | 3 | false | null |
| 40～42 個だけを対象に 3 件を判定 | 3 | true | false |

`Integers` は両端を含む整数を既定で昇順に返します。`nearestTo` を指定すると、その値に近い順に、同じ距離なら小さい値から試します。範囲外の値も目標にできます。下限が上限を超えると、呼び出し時に `ArgumentOutOfRangeException` を送出します。

`Scan` は任意の入力列と、参照型のモデルを返すファクトリを受け取ります。`maxChecks` は 0 以上、`maxMatches` は 1 以上（既定値は `int.MaxValue`）です。判定する入力ごとにファクトリを 1 回呼びます。どちらかの上限に達すると、末尾かどうかを確かめるために列挙をもう 1 回進めることがあります。その入力ではファクトリを呼びません。読み出すと要素が消えるキューなどを避け、副作用のない入力列を使ってください。保持する結果を絞るには採用件数に小さい上限を指定します。採用が 0 件の場合や、採用上限を 1 件にした場合は、複数の候補を蓄える中間リストを作りません。`cancellationToken` で取り消すと `OperationCanceledException` が発生します。

全件を判定したときも、結論は渡した入力列の範囲に限られます。変更してよい項目と探索範囲はアプリで決めます。注文を変更する前に顧客の同意を得て、保存時に在庫と予算を再確認してください。

## 変更した項目に関係する規則を調べる

Invariants 1.2.0 では、開始時刻を変更したときに、開始の範囲と終了との前後関係だけを確認できます。モデルに `GenerateRules = true` を指定し、次の例を新しいコンソールの `Program.cs` で実行してください。

```csharp
using System;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using Immutive.Invariants;

var input = new Window.Input(Start: 30, End: 20);
foreach (var rule in Window.Rules.Where(r => r.Members.Contains(nameof(Window.Start))))
    Console.WriteLine($"{rule.Code} {rule.IsSatisfied(input)}");

var (model, violations) = input.Evaluate();
Console.WriteLine(model is null ? violations[0].Code : "OK");

[GenerateInvariantFactory(GenerateRules = true)]
public sealed partial class Window
{
    [Range(0, 60)] public int Start { get; }
    [Range(0, 60)] public int End { get; }

    [Invariant(nameof(Start), nameof(End), Code = "Order")]
    private static bool Ordered(int start, int end) => start <= end;
}
```

```text
RangeAttribute True
Order False
Order
```

開始の範囲は満たしますが、終了を超えています。`Rules` の要素は宣言ごとに 1 件です。必須と範囲をプロパティ順に、続いて独自規則を宣言順に返します。`Code` と引数順の `Members` が同じ宣言もあります。番号を永続化せず、関係する宣言をすべて調べます。入力項目と編集を許可する欄は区別してください。

`Input` は未検証の値です。`IsSatisfied` は成立なら true、違反なら false、必須参照が null で独自規則を呼べないときは null を返します。必須検査自体は false です。例外は呼び出し側に伝わります。選んだ規則が通っても全体が正しいとは限りません。確定時は `Evaluate()` で `TryCreate` を 1 回呼び、モデルと全違反を受け取ります。個別判定済みの規則も再実行します。結果を保持すれば表示のために再検証する必要はありません。入力が変われば新しい値で評価してください。

既定では追加のコードを生成しません。有効にすると生成量が増えます。型とメンバーの名前に `Input`、`Rules`、プロパティ名に `Evaluate` は使えません。同名の外部型は完全修飾してください。

## 入力途中で判定できる規則を調べる

Invariants 1.3.0 では、容量 8 のキューに対し、割当数の省略は保留、0 は違反、明示的な null は自動割当として区別できます。次の例を新しいコンソールプロジェクトで実行します。

```csharp
using System;
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

var proposal = new Pool.Partial { Capacity = 8 };
var first = proposal.Evaluate();
Console.WriteLine($"Missing {first.Missing[0]}");

var invalid = (proposal with { Count = 0 }).Evaluate();
if (invalid.Violations[0].DeclaredRange is { } bounds)
    Console.WriteLine($"{bounds.Minimum}..{bounds.Maximum}");

var automatic = (proposal with { Count = null }).Evaluate();
Console.WriteLine(automatic.Model is null ? "Rejected" : "Automatic");

[GenerateInvariantFactory(GeneratePartial = true)]
public sealed partial class Pool
{
    [Range(1, 64)] public int? Count { get; }
    public int Capacity { get; }

    [Invariant(nameof(Count), nameof(Capacity))]
    private static bool Fits(int? count, int capacity) => count is null || count <= capacity;
}
```

```text
Missing Count
1..64
Automatic
```

`GeneratePartial` は `GenerateRules` と独立して指定できます。初期化子や `with` によるコピーを使います。どの規則も読まない項目でも、省略すれば未指定です。`default`、0、null を代入すると指定済みになります。必須参照の null は必須違反になり、その参照を必要とする規則を呼びません。null 許容整数の null は範囲検査を通ります。独自規則で拒否することもできます。

`Evaluate()` は `(Model, Violations, Missing)` を返します。未指定がある間は引数がそろった規則だけをファクトリ順に検査し、違反がなくてもモデルは null です。未指定名はプロパティ順です。編集権限や次の質問はアプリで決めます。全項目がそろえば `TryCreate` を 1 回実行します。モデルが null 以外の場合だけ成功です。例外は呼び出し側に伝わります。部分評価を有効にすると生成量が増え、型とメンバーの名前に `Partial`、プロパティ名に `Evaluate` は使えません。

1.3.0 で再ビルドすると、範囲違反と、生成した場合は `Rules` 内の範囲規則から、`DeclaredRange` で宣言ごとの両端を含む整数範囲を取得できます。この例の 9 は範囲内でも容量を超えます。診断に入力値は追加しません。独自規則はコードが `RangeAttribute` でも範囲情報を持ちません。旧生成コードでも null になり、他の制約の有無は判断できません。

## 対象モデル

- **INV001** — 最上位にジェネリックでない sealed partial class または位置指定のない sealed partial record を 1 回だけ宣言します。型にだけ `partial` を付け、プロパティは初期値のない public get 専用の自動プロパティにします。生成器が private コンストラクターを作ります。継承、追加のコンストラクター、可変状態、`init`、`set` は使用できません。
- **INV002** — 名前が重複しない static bool の規則、または `int` か `int?` のプロパティに両端を含む `Range(int, int)` を 1 つ以上指定します。規則の引数は属性に列挙した異なるプロパティの順序・型に合わせます。ほかの検証属性は診断の対象です。
- **INV003** — 型の内部でもコンストラクターを直接呼び出さず、ファクトリを使います。
- **INV004**（情報、1.1.0）— 整数の比較が許容範囲と矛盾しています。例えば `[Range(1, 64)]` と `static bool Fits(int n) => n > 64;` を同時に満たす値はありません。診断が示す箇所の範囲、引数順、比較演算子を確認します。対象は式形式で書いた、非 null の `int` 引数や整数定数の直接比較（`<`、`<=`、`>`、`>=`、`==`、`!=`）1つです。リテラルの定数畳み込みと `int.MinValue`、`int.MaxValue` も含みます。他の生成器により参照先が変わりうる名前付き定数は除外します。INV004 は規則ごとの検査です。組合せについては後述の INV005 を参照してください。診断が出なくても有効な入力の存在は保証されません。コマンドラインでも表示するには `.editorconfig` の `[*.cs]` で `dotnet_diagnostic.INV004.severity = warning` を指定します。実行時の検証は変わりません。

bool、char、8・16・32・64 ビットの符号付き・符号なし整数、float、double、decimal、DateOnly、TimeOnly、DateTime、DateTimeOffset、TimeSpan、Guid、列挙型と、それぞれの null 許容型を使えます。string と string? にも対応します。省略した値の null や列挙型の未定義値もそのまま規則に渡すので、許可する値やフラグの組み合わせを規則で判定します。int? の Range は null を許可します。string に null を渡すと `RequiredAttribute` 違反となり、その値を必要とする規則のみ保留します。Reflection、unsafe、診断の抑止による迂回は保証対象外です。

同じコンパイルで `[GenerateInvariantFactory]` を指定する別のモデルを子として使えます。部分更新では、変更した子と変更しない子を一緒に親のファクトリへ渡します。ファクトリは子を再検証せずに使い、親の規則を判定します。必須の子が null なら `RequiredAttribute` 違反となり、任意の子なら null も規則に渡ります。コレクション、自分自身の型、別アセンブリの子モデルは対象外です。[配送計画の例](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/website/invariants/Program.cs)で試せます。

## 同時に満たせない規則を調べる

最小枠数を 8 以上にすると、容量の上限が 7 のキューには収まりません。個々の規則は成立しても、同時に満たせないときは Invariants 1.4.0 が **INV005** を通知します。パッケージを参照するプロジェクトに次の例を追加します。

```csharp
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

[GenerateInvariantFactory]
public sealed partial class QueueLimits
{
    [Range(1, 64)] public int Minimum { get; }
    [Range(1, 64)] public int Capacity { get; }

    [Invariant(nameof(Minimum))]
    private static bool Required(int n) => n >= 8;

    [Invariant(nameof(Minimum), nameof(Capacity))]
    private static bool Fits(int min, int cap) => min <= cap;

    [Invariant(nameof(Capacity))]
    private static bool Ceiling(int n) => n <= 7;
}
```

コマンドラインで確認するには `.editorconfig` の `[*.cs]` に `dotnet_diagnostic.INV005.severity = warning` を設定し、`dotnet build` を実行します。既定の重大度は情報です。診断には Required、Fits、Ceiling と比較対象の項目が表示されます。業務上、容量 8 を許可できるなら Ceiling を `n <= 8` に直して再ビルドします。診断が消え、`QueueLimits.Create(8, 8)` が成功します。どの要件を見直すかは利用側で判断します。

モデルごとに宣言順で先頭 128 件の対象比較を組み合わせ、矛盾を最大 1 件通知します。INV004 と同じ非 null の int 引数同士、または引数と整数定数を式形式のメソッドで直接比較します。演算子は `<`、`<=`、`==`、`>=`、`>` です。単独で不成立の比較は INV004 が扱います。同じ引数同士の比較、`!=`、入力を使った算術式、null 許容の引数、複合条件、ブロック形式は INV005 の対象外です。対象外の規則が混ざっていても、対象の規則だけで矛盾すれば通知します。診断がなくても解の存在は保証されません。実行時の検証や構築は変わりません。外部ソルバーは不要です。

## 成立範囲と変更の影響を調べる

在庫が40個から38個に減ったとき、36〜45個の注文のうち、どれが新たに受けられなくなるでしょうか。[受注の例](#希望に最も近い受注可能な数量を探す) の `OrderLine` をそのまま使えます。1.5.0 で追加した `--analyze` は、指定範囲の各入力を実際の `TryCreate` で検査します。

**信頼できるビルドと架空のデータを使ってください。** ツールは同じプロセスの権限でコードを実行し、入力や違反を表示します。決定的で副作用のない規則を使い、記録用ビルドや本番環境での実行は避けてください。探索件数の上限は1回の呼び出し時間を制限しません。

1. 受注の例を `Orders` という .NET 10 コンソールプロジェクトで `dotnet build -c Release` します。プロジェクト名が違う場合は次の DLL 名を置き換えてください。
2. 1.8.0 の nupkg を ZIP として開き、`tools/CompareInvariants.cs.txt` をディレクトリごと取り出します。モデルの実行に必要な依存ファイルは DLL と同じ場所に残します。
3. プロジェクトのディレクトリで、モデルに対応した .NET SDK 10 以降を使って実行します。アプリの起動やモデルの書き換えは不要です。

```sh
dotnet run --file tools/CompareInvariants.cs.txt -- --analyze bin/Release/net10.0/Orders.dll OrderLine Quantity=36..45 Stock=40 BudgetYen=15548 --change Stock=38
```

最初の `Accepted Quantity: 36, 39` が変更後は `Accepted Quantity: 36` になります。`Newly rejected` の例で、数量39が `OrderLimit` に違反したと分かります。この比較は差があるため終了値は1です。変更指定を外し、`Quantity=40..42` に絞ると、3件すべてが拒否されます。これは指定範囲だけの結果です。

- `--analyze` の後に DLL とモデルの完全名を渡します。入力はすべて null 非許容の `int` が対象です。大文字・小文字を区別して `項目名=整数` で固定し、`項目名=下限..上限` で両端を含む範囲を指定します。範囲外の入力も検査できます。省略した項目は宣言した `Range` を使い、宣言がない場合は指定が必要です。
- `--change` は固定した1項目を別の整数に置き換え、ほかの値を揃えて比較します。規則の変更を調べる場合は代わりに `--against 別のDLL` を使います。両版の入力名・型・順序が同じことが必要です。省略した項目は両版の宣言範囲を覆う最小の区間を調べます。受否と順序付きの違反コード・対象名を比較し、文言、範囲情報、モデルの内容は比較しません。
- 成立例、拒否の組合せ別の件数と例、比較時は差の種類ごとの件数と例を表示します。可変項目が1つなら連続する成立値をまとめます。区間と拒否の組合せは各12件まで表示し、省略を明記します。複数の規則が同じコードと対象を持ち得ます。違反の一覧は最小の矛盾集合や修正方法を示すものではありません。
- 最後の入力から先に値を増やし、既定で最大4,096組を調べます。`--limit 10000` のように上限を変えられます。代表例は再検査します。組合せ数は各範囲の大きさの積なので、まず分かっている値を固定してください。
- 全件終了時、単独なら成立ありで0、なしで1です。比較なら差なしで0、差ありで1です。打ち切り、エラー、対象外は2です。`Incomplete` は先頭部分の観測だけです。途中で差を見つけても2を返します。実際の注文を変更・確定する前に、アプリ側で承諾と最新の在庫を確認してください。

## 成立例か矛盾する規則を探す

在庫40個がすべて予約済みのとき、0〜100個の範囲で新たに受注できる数量はあるでしょうか。Invariants 1.6.0 では、どの数量も受けられない理由と、予約が1個減ったときに受けられる数量を確認できます。

`Orders` という名前の .NET 10 コンソールプロジェクトに [1.8.0 を導入](#モデルのプロジェクトに導入する)し、`Orders.csproj` と同じディレクトリに次の `Allocation.cs` を追加します。`Program.cs` はそのまま残します。

```csharp
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

[GenerateInvariantFactory]
public sealed partial class Allocation
{
    [Range(0, 100)] public int OnHand { get; }
    [Range(0, 100)] public int Reserved { get; }
    [Range(1, 100)] public int Quantity { get; }

    [Invariant(nameof(Reserved), nameof(Quantity), nameof(OnHand), Code = "Stock")]
    private static bool Fits(int reserved, int quantity, int onHand) => reserved + quantity <= onHand;
}
```

1.8.0 のパッケージから `tools/CompareInvariants.cs.txt` をディレクトリごとプロジェクトに取り出します。**入力記録を有効にしていない信頼済みのビルドと架空のデータだけを使ってください。** ツールは規則と生成ファクトリを実行し、入力を表示します。規則は同じ入力で常に同じ結果を返し、副作用のないものにします。プロジェクトのディレクトリで .NET SDK 10 以降を使って実行します。

```sh
dotnet build Orders.csproj -c Release
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Allocation OnHand=40 Reserved=40 Quantity=0..100 --minimum
```

`Conflict: Range(Quantity), Fits` と表示され、終了値は 1 です。0個は在庫に収まりますが、注文数の下限に届きません。1個は下限を満たしますが、在庫が足りません。`Without` の各行は、宣言を1件外したときに**表示された組合せの残りの規則**を満たす入力です。組合せに含まれない規則に違反する場合もあります。`Fits` はメソッド名です。違反コードは `Stock` です。

次に、予約済みの数量を39個にして成立例を1件探します。

```sh
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Allocation OnHand=40 Reserved=39 Quantity=0..100
```

ツールは `TryCreate` で成立を確認し、`Witness: OnHand=40, Reserved=39, Quantity=1` を表示します。終了値は 0 です。保存前にはアプリで最新の在庫を確認してください。

- 大文字・小文字を区別し、`項目名=整数` または両端を含む `項目名=下限..上限` で探索範囲を固定します。省略した項目は符号付き32ビット整数の全域を使います。宣言した `Range` はそれぞれ、個別に外せる規則1件として数えます。
- 既定では、表示された組合せからどの規則を1件外しても残りが成立します。より少ない規則で矛盾する別の組合せがあるかもしれません。`--minimum` は少ない件数の組合せも調べ、規則数が最も少ないものを1組返します。調べる組合せは指数的に増える場合があります。
- ツールは探索範囲を分割し、成立しない領域をまとめて除外します。`--limit N` は矛盾の確認も含めて調べる領域数の上限で、既定は 4,096 です。完了前の上限到達、非対応のコード、エラー、再実行時の不一致では終了値は 2 となり、成立するかは未確定です。
- 通常の C# ビルドで、入力は null 非許容の `int` が最大64項目、規則は最大128件です。コンパイル後の命令を規則メソッドごとに最大512バイトまで読み取ります。引数と定数の読み込み、符号付き比較、等値判定、あふれると折り返す32ビットの加減算に対応します。分岐、他のメソッドの呼び出し、`checked` 演算がある場合は、[`--finite`](#金額と承認条件から受注できる入力を探す) または範囲を絞った [`--analyze`](#成立範囲と変更の影響を調べる) を試してください。

## 2倉庫の出荷数を Z3 で調べる

2倉庫で合わせて1,000,000,001個の注文が入り、契約上の出荷上限は合計10億個です。倉庫ごとの配分は約10の18乗通りあります。1.7.0 では、標準探索が途中で止まったとき、同じビルドのまま Z3 で矛盾する規則を絞り込めます。

[前の例](#成立例か矛盾する規則を探す)の `Orders` に、次の `Split.cs` を追加します。`A` と `B` は各倉庫の出荷数、`Demand` は必要数です。

```csharp
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

[GenerateInvariantFactory]
public sealed partial class Split
{
    [Range(0, 1_000_000_000)] public int A { get; }
    [Range(0, 1_000_000_000)] public int B { get; }
    public int Demand { get; }

    [Invariant(nameof(A), nameof(B), nameof(Demand))]
    private static bool Requested(int a, int b, int demand) => a + b >= demand;

    [Invariant(nameof(A), nameof(B))]
    private static bool Available(int a, int b) => a + b <= 1_000_000_000;
}
```

```sh
dotnet build Orders.csproj -c Release
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Split A=0..1000000000 B=0..1000000000 Demand=1000000001 --minimum
```

既定の4,096区画で探索が打ち切られ、終了値は 2 です。合計に対する2つの条件を個別に見ると、それぞれが成立し得る区画が多く残ります。

**Z3 を使うときだけ**、[公式 Z3 4.15.4](https://github.com/Z3Prover/z3/releases/tag/z3-4.15.4) の対応する ZIP を取得して展開します。次はホームディレクトリに展開した例です。Windows では付属の DLL を実行ファイルと一緒に残します。

| 検査環境 | ZIP | シェル変数の設定（Linux は sh、Windows は PowerShell） |
| --- | --- | --- |
| Linux x64 | `z3-4.15.4-x64-glibc-2.39.zip` | `Z3="$HOME/z3-4.15.4-x64-glibc-2.39/bin/z3"` |
| Windows x64 | `z3-4.15.4-x64-win.zip` | `$Z3 = "$HOME/z3-4.15.4-x64-win/bin/z3.exe"` |

Z3 は [MIT ライセンス](https://github.com/Z3Prover/z3/blob/z3-4.15.4/LICENSE.txt) です。パッケージに Z3 本体は含まれません。ほかの版、macOS、Arm64 での動作は未確認です。Invariants 本体、生成器、通常のビルドや標準探索は Z3 を取得・起動しません。

```sh
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Split A=0..1000000000 B=0..1000000000 Demand=1000000001 --minimum --z3 "$Z3"
```

終了値 1 で `Conflict: Requested, Available` が得られます。`Without Requested` は合計10億個以下、`Without Available` は合計1,000,000,001個以上の例です。必要数だけを1個減らして再実行します。

```sh
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Split A=0..1000000000 B=0..1000000000 Demand=1000000000 --minimum --z3 "$Z3"
```

今度は終了値 0 で、`Witness` に合計10億個になる配分が1組表示されます。配分は一意ではありません。

- `--z3` は `--solve` 専用です。信頼済みの実行ファイルを絶対パスで指定します。対応する整数式と入力範囲がローカルの子プロセスに標準入力で渡ります。C# の規則を別の言語で書き直す必要はありません。対応命令と最小性の意味は標準探索と同じです。
- `--z3` 使用時の `--limit` は全体の問い合わせ回数（既定4,096回）です。部分集合の検査も含め、問い合わせごとにプロセスを起動します。`--timeout-ms` は全体の探索時間の予算（既定30,000ミリ秒）です。OS の処理やアプリの実行を指定時間で必ず停止する保証はありません。
- 成立例は元の規則と生成ファクトリで再検査します。解なしの判定は Z3 を信頼します。実行ファイルの欠落、`unknown`、不正な応答、異常終了、予算超過では終了値 2 で未確定です。実行ファイルと入力を確認し、必要なら範囲を絞るか、`--z3` と `--timeout-ms` を外して標準探索で調べてください。

## 金額と承認条件から受注できる入力を探す

承認前の請求払いでは、合計を小数第2位に丸めて500以下なら受注できます。単価が500.005から500.006に上がると、同じ数量で受注できるでしょうか。

.NET 10 のコンソールプロジェクト `Orders` に [1.8.0 を導入](#モデルのプロジェクトに導入する)し、パッケージから `tools/CompareInvariants.cs.txt` をディレクトリごと取り出します。`Program.cs` は残し、次を `Quote.cs` に保存します。通常の C# の規則に `if`、`switch`、短絡評価や `decimal.Round` を使えます。

```csharp
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

public enum Payment { Card, Invoice }

[GenerateInvariantFactory]
public sealed partial class Quote
{
    public long OrderId { get; }
    public decimal UnitPrice { get; }
    [Range(1, 100)] public int Quantity { get; }
    public bool Approved { get; }
    public Payment Method { get; }

    [Invariant(nameof(OrderId))]
    private static bool Registered(long id) => id > 0;

    [Invariant(nameof(Method), nameof(Approved), nameof(UnitPrice), nameof(Quantity))]
    private static bool Credit(Payment method, bool approved, decimal price, int quantity)
    {
        if (price < 0m) return false;
        return method switch
        {
            Payment.Card => true,
            Payment.Invoice => approved || decimal.Round(price * quantity, 2) <= 500m,
            _ => false
        };
    }
}
```

**信頼できるビルドと架空のデータを使ってください。** `--finite` は不正な数量なども含め、各規則の引数について指定した全組合せを実行し、入力例を表示します。範囲内で必ず終了し、副作用がなく、同じ入力で同じ結果になる規則を使います。

```sh
dotnet build Orders.csproj -c Release
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Quote --finite OrderId=4000000001 UnitPrice=500.005..500.008 Quantity=0..1 Approved=false Method=Invoice --minimum
```

単価は0.001刻みの4候補です。`500.005` は偶数丸めで `500.00` になり、数量1の `Witness` が見つかります（終了値0）。次に単価の下限だけを上げます。

```sh
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Quote --finite OrderId=4000000001 UnitPrice=500.006..500.008 Quantity=0..1 Approved=false Method=Invoice --minimum
```

`Conflict: Range(Quantity), Credit` と表示されます（終了値1）。数量0は与信の規則を満たしますが、最低数量に届きません。数量1では与信上限を超えます。`Approved=true` に変えると数量1で成立します。`--minimum` はこの範囲で件数最小の矛盾を1組、既定はどの1件を除いても残りが成立する組を1組示します。

### 範囲と限界

- **指定した値の組合せだけ**が判定対象です。全入力（最大64項目、非 null 許容）を指定します。`int` と `long` は1刻み、`decimal` は両端の小数桁数を揃え、末尾の桁を1ずつ進めます。両端を含みます。符号は負数の `-` だけを使い、不要な先頭のゼロ、指数、負のゼロ、丸めが必要な値は指定できません。
- 単一値やカンマ区切りの一覧も使えます。例は `UnitPrice=1.0,1.00`（桁数を保持）、`Approved=false,true`、`Method=Card,Invoice` です。列挙型は宣言済みの名前を大文字・小文字まで合わせます。重複や同じ列挙値の別名の併記は不可です。
- 最大128規則です。各規則が使う項目の組合せ数を足した `Rule rows` と、探索全体の区画数を `--limit N` で別々に制限します（既定は各65,536。表の合計行数と各入力の候補数は最大100万）。この例の初回は数量2行、注文番号1行、与信8行で計11行です。複数明細の総額など、1規則が多くの項目を使うと上限に達しやすくなります。
- [Z3 を使う場合](#2倉庫の出荷数を-z3-で調べる)は `--z3 "$Z3"` を追加します。ローカルの Z3 は評価済みの表の添字を組み合わせます。区画数の代わりに問い合わせ回数を数えます。表の上限は同じです。成立例を規則と生成ファクトリで再確認し、解なしの判定は Z3 を信頼します。
- 例外、上限到達、未対応の入力は終了値2で未確定です。実行時の例外を解消し、範囲を絞るか、必要な行数を確認して上限を調整してください。広い整数範囲の単純な比較には [従来の探索](#成立例か矛盾する規則を探す) も使えます。

## 変更前後の規則を比較する

`start <= end` を `start < end` に変えると、開始と終了がともに 0 の時間帯が拒否されます。別の仕様を書かずに、このような例を探して回帰テストに残せます。

1.1.0 のソースにある `tools/CompareInvariants.cs` を使います。1.1.0 のパッケージでは、通常のコンパイルに混ざらないようにファイル名が `tools/CompareInvariants.cs.txt` です。下のコマンドでもそのまま指定します。公開済みの 1.0.0 には含まれません。アプリの変更前後を依存ファイルごと別のディレクトリにビルドします。次のパスとモデルの完全名を置き換え、このディレクトリで .NET SDK 10 以降を使って実行してください。**信頼できるビルドだけを指定してください。** アセンブリの読み込み先は分かれますが、両ファクトリは同じプロセスの権限で動きます。

```sh
dotnet run --file tools/CompareInvariants.cs -- before/App.dll after/App.dll Window --test before/WindowRegression.cs
```

`The two application DLLs have identical bytes` と表示されたら、変更したソースをビルドしたか、出力先を正しく指定したかを確認します。必要なら変更後のアプリを再ビルドして同じコマンドを実行します。依存先だけが異なる場合もあるため、両方のファクトリの比較は続行します。表示がなくても規則が変わったとは限りません。

`Newly rejected: Window(Start = 0, End = 0)` と、新たな違反 `Order` を確認できます。新しく許可する入力や、両方で拒否する場合に違反コードや対象名の並びが変わる入力も表示します。翻訳文と成功時のインスタンスの内容は比較しません。

種類ごとに最初に見つかった例を表示します。同じ種類の別の入力で、変更前か変更後の違反コード、対象名、またはその順序が代表例と異なるときは、代表例の下に注記が出ます。その差も確認してください。注記だけでは、変更された規則の数は分かりません。

`--test` は見つけた種類ごとに代表例を1件選び、**変更前**の挙動を検査するファイルを新規作成します。モデルにアクセスできるテストプロジェクトに移し、テストから `InvariantRegression.Run();` を呼びます。同名の型がある場合は生成したクラス名を変更します。両版で動かし、意図した仕様変更か確認してから期待値を採用してください。既存ファイルは上書きしません。表示だけなら `--test` は省略できます。

対象は入れ子でない非ジェネリックのモデルで、両版の入力名、順序、型が同じものです。`int`、`bool`、`int?`、`bool?` について、境界やその前後、許容される null、コンパイル後の規則に含まれる整数定数の一部などを試します。別のメソッドで計算した境界などを見逃すことがあります。**差が見つからなくても同値性は保証されません。** 業務上重要なテストや実行時の検査を残してください。

1回の比較で試す入力は既定で最大 4,096 件です。`--limit N` で調整できます。差があれば打ち切った場合も終了値は 1 です。選んだ入力を最後まで試して差がなければ 0、エラー、対象外、または差が見つからないまま打ち切った場合は 2 です。通常ビルドでは実行しません。

### 既存のテストに渡した入力を再利用する

注文数や時間帯を計算してファクトリに渡すテストがあれば、すべての違反を検査していなくても、同じ入力で両版の結果を比較できます。テストやモデルの C# を変更する必要はありません。

1.1.0 の生成器と `tools/CaptureInvariants.rsp` を使い、テストを専用の場所にビルドします。このテストを実行するときだけ、環境変数 `IMMUTIVE_INPUTS` に自分だけが読める新しいディレクトリの絶対パスを指定します。次はテストプロジェクトでの POSIX シェルの例です。`tools` は1.1.0 のパッケージの tools ディレクトリに、プロジェクト名、アセンブリ名、モデル名は実際の名前に置き換えてください。

```sh
work=$(mktemp -d) &&
dotnet test Tests.csproj --artifacts-path "$work/build" -p:CompilerResponseFile="$PWD/tools/CaptureInvariants.rsp" --environment "IMMUTIVE_INPUTS=$work/inputs" &&
dotnet run --file tools/CompareInvariants.cs.txt -- before/App.dll after/App.dll Window --inputs "$work/inputs" --explore --test "$work/WindowRegression.cs"
```

コンソールから実行するテストでは、同じ出力先と応答ファイルを `dotnet build` に指定し、ビルドしたテストの実行時だけ `IMMUTIVE_INPUTS` を設定します。比較する DLL は通常ビルドで用意します。記録用ビルドは配布しないでください。既にコンパイラの応答ファイルを使う場合は、その設定を保って記録用のシンボルを追加してください。

**架空のテストデータだけを使ってください。** 記録用にビルドしたプロジェクト全体で、対象型のファクトリが拒否した入力も記録します。探索結果の表示が 1 件でも、多数の候補が記録される場合があります。数値や表示例に機密情報が含まれる可能性があります。ディレクトリと出力は非公開にし、確認後に破棄してください。ファイルへの書き出しには記録用ビルドと環境変数の両方が必要です。読み込んだアセンブリごとに1モデルあたり最大4,096組の異なる入力を保存します。毎回新しい場所を使い、テストが正常に完了したことを確認してください。

- `--inputs DIR` は変更前のアセンブリ名、モデル、引数名と型の並びが一致する記録を優先し、次に通常の候補を試します。対象モデルの記録がない場合や引数の不一致はエラーです。テストで観測した結果を期待値として読み込むことはありません。
- `--explore` は整数の前後、両端を含めて128個以内の範囲、範囲が同じ2項目の等値を追加で試します。他の値は可能な限りテストの入力を保ちます。単独でも既定値から探索できます。例えば `start == end && start + end == 34` は、テストで 17 を渡していなくても検出できる場合があります。
- 代表例には入力の出所を表示します。重複を除いた全候補で `--limit` を共有するため、記録が多いと他の候補を試す余地が減ります。記録または比較が打ち切られ、差が見つからなければ終了値は 2 です。確認範囲が重要な場合は通常の比較も別に実行してください。どちらでも見逃しは残ります。
