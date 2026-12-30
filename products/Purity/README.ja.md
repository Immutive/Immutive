# Immutive.Purity

C# の計算結果を変える隠れた入力を見つけます。検査を指定した関数が別の関数を通して可変の税率を読むと、読み取り箇所と呼び出し経路がわかります。

[English](README.md) ・ [実行例](examples/QuickStart/Program.cs) ・ [アセンブリ全体で使う例](examples/DefaultRules/Program.cs) ・ [値を作る例](examples/ConstructionRules/Program.cs) ・ [明細を更新する例](examples/ProjectionRules/Program.cs) ・ [配送の集計](examples/DeliveryRules/Program.cs)

## 計算を検査する

ソースから試せる開発版です。.NET SDK 10.0.405 と 11.0.101 を用意し、`products/Purity` でローカルパッケージを作って実行します。

```sh
dotnet pack src/Immutive.Purity -c Release -o ./bin/feed
dotnet restore examples/QuickStart --source ./bin/feed
dotnet run --project examples/QuickStart --no-restore
```

`Tax: 800 cents`、`Duration: 480 minutes`、`Name: Ada Lovelace`、`Code and unit check: True` が表示されます。別の C# プロジェクトでは、次の参照を ItemGroup に加え、ローカルのパッケージソースから復元します。Roslyn Analyzer と内部属性を生成する Source Generator が同梱されます。実行時の製品 DLL や他の Immutive 製品は不要です。

```xml
<PackageReference Include="Immutive.Purity" Version="1.0.0-rc.3" PrivateAssets="all" />
```

価格は整数ドル、税率は整数パーセントで、積がセント単位の税額になります。最初の計算は可変の税率を参照します。次の計算では税率を引数で受け取ります。

```csharp
using Immutive.Purity;

static class Settings { public static int Rate = 8; }

static class Invoice
{
    [Pure]
    public static long Tax(int price) => Calculate(price);

    private static long Calculate(int price) => (long)price * Settings.Rate;
    // PURE001  Invoice.Tax -> Invoice.Calculate reads Settings.Rate

    [Pure]
    public static long Tax(int price, int rate) => (long)price * rate;
    // Tax(100, 8) returns 800
}
```

## 診断を読んで直す

| ID | 既定 | 意味と対応 |
|---|---|---|
| PURE001 | 警告 | `[Impure]` の呼び出し、可変の静的フィールドや自動プロパティ、時計へのアクセス、コンソール出力、呼び出し側の配列の更新などがあります。必要な時点の値を引数にし、書き込みは呼び出し側に移します。 |
| PURE002 | 情報 | 明示的な throw、算術例外、null 参照などで計算が中断する場合があります。int 同士の積は `checked((long)p * q)` で乗算前に拡張します。`checked((long)(p * q))` は拡張の前にあふれる可能性があります。 |
| PURE003 | 警告 | 純粋性を確認できません。表示されたシグネチャ、呼び出し先、演算を確認します。`Math.Sign(x)` などの外部呼び出しは未確認です。 |
| PURE004 | 警告 | 信頼宣言を適用できません。メソッドの引数型と順序、条件の引数名と値の型、宣言の重複を確認します。 |
| PURE005 | 情報 | この呼び出しは利用者の信頼宣言に依存しています。関連箇所から宣言に戻り、実装が契約を守るか確認します。 |
| PURE006 | エラー | 同じ宣言に `[Pure]` と `[Impure]` があります。片方を外します。 |

`[assembly: PureByDefault]` を付けると PURE001、PURE003、PURE004 が既定でエラーになり、PURE002 と PURE005 は情報のままです。警告から始める場合は `.editorconfig` でルールごとに指定します。

検査対象のメンバーやラムダ式ごとに PURE001、PURE003、PURE002 の優先順で主な診断を1件報告します。修正後に再ビルドして残る診断を確認します。PURE004 は未使用の宣言にも出ます。PURE005 は検査でたどった該当の呼び出しに別途出ます。情報レベルはコンソールに表示されない場合があります。次の `.editorconfig` で問題をビルドエラーにできます。利用者の仮定に頼る呼び出しも禁止する場合は `dotnet_diagnostic.PURE005.severity = error` を追加します。

```ini
[*.cs]
dotnet_diagnostic.PURE001.severity = error
dotnet_diagnostic.PURE002.severity = error
dotnet_diagnostic.PURE003.severity = error
dotnet_diagnostic.PURE004.severity = error
```

符号付き整数の除算では、ゼロを除外しても `MinValue / -1` が残ります。除算と剰余では、同じ int または long 引数が正のときだけ計算する `q > 0 && p / q <= limit`、`q > 0 ? p / q : 0` や、最後の return の直前にある `if (q <= 0) return false;` を判別できます。正でないときに何を返すかは業務規則に合わせます。負の除数も使う場合は、例えば `q != 0 && q != -1` で危険な2値を除外した経路も判別できます。複雑な事前判定では PURE002 が残ることがあります。

## 未確認のコードに混ざった副作用を検出する

既存コードへ段階的に導入するときは、上の厳格な設定の代わりに次の設定を `.editorconfig` に貼り付けます。検出した副作用と無効な仮定はビルドを止め、未確認の箇所と例外の可能性は IDE の提案に残します。属性と既定の重大度は rc.2 と同じです。

```ini
[*.cs]
dotnet_diagnostic.PURE001.severity = error
dotnet_diagnostic.PURE002.severity = suggestion
dotnet_diagnostic.PURE003.severity = suggestion
dotnet_diagnostic.PURE004.severity = error
dotnet_diagnostic.PURE005.severity = suggestion
```

既存の見積関数がインターフェイスを通じて注文金額を取得しているとします。次の2つの計算を同じファイルに置いてビルドします。

```csharp
interface IOrder { int Cents { get; } }

static class Pricing
{
    [Immutive.Purity.Pure]
    public static int Quote(IOrder order) =>
        order.Cents + (System.DateTime.Today.DayOfWeek == System.DayOfWeek.Sunday ? 0 : 50);

    [Immutive.Purity.Pure]
    public static int GivenDay(IOrder order, System.DayOfWeek day) =>
        order.Cents + (day == System.DayOfWeek.Sunday ? 0 : 50);
}
```

- `Quote` は型を検証できないままでも `System.DateTime.Today` に PURE001 を報告し、ビルドが失敗します。
- `GivenDay` は呼び出し側が曜日を指定するため、時計への依存が消えます。未確認の入力に対する PURE003 は残ります。`Quote` を削除すると上の設定でビルドできます。さらに `IOrder order` を `int cents` に変更し、`order.Cents` を `cents` に置き換えれば、この例では PURE003 も消えます。

到達し得る時計や GUID、共有状態、引数の配列やフィールドへの直接の書き込み、`Console.WriteLine`、`File.WriteAllText`、環境変数、`Random.Shared` などを確認します。呼び出したローカル関数や安定したローカル変数に保持したラムダも一部追跡します。組み込みの短絡演算、定数分岐、実行されない文の一部では副作用を報告しません。プロパティの単純代入では setter を調べます。

すべての別名、実行時の呼び出し先、後で実行される関数、フィルターや制御フローを網羅できません。`out` の結果や呼び出し先だけで見える引数の更新は未確認になることがあります。1件目の副作用や解析上限の先に別の原因が残る場合もあります。PURE001 がないだけでは純粋性を保証できません。保証が必要な計算では PURE003 もエラーにします。

## 文字列と複合条件を検査する

QuickStart では `first + " " + last` で氏名を作ります。次の注文例では、空のコードを拒否し、数量が 1～100 のときだけ単価の整数部分を調べます。範囲外の数量は別の規則で報告する想定です。

```csharp
[Pure]
public static bool CodeAndUnitFit(string? code, int q, int amount) =>
    !string.IsNullOrEmpty(code) && code.Length <= 8 && (q < 1 || q > 100 || amount / q <= 100);

[Pure]
public static bool MatchesCode(string a, string b, StringComparison mode) =>
    (mode == StringComparison.Ordinal || mode == StringComparison.OrdinalIgnoreCase)
    && string.Equals(a, b, mode);
```

- `CodeAndUnitFit("PO-7", 2, 200)` は true です。`&&` を `&` に変えると null でも長さを読み、数量の判定の `||` を両方 `|` にすると 0 でも除算するので、それぞれ PURE002 が出ます。長さを 0 と扱える場合は `code?.Length ?? 0` も使えます。`string` の非 null 注釈や `!` だけでは null を除外しません。
- `MatchesCode("ab", "AB", StringComparison.OrdinalIgnoreCase)` は true です。序数比較以外は false にする規則です。比較方法を調べずに `string.Equals(a, b, mode)` を呼ぶと、現在のカルチャーに依存する可能性があり PURE003 が出ます。同じメソッドでも呼び出し箇所ごとに条件を確認します。

## 信頼する標準ライブラリの範囲

.NET 中核ライブラリの実際の呼び出し先を照合し、引数も検査します。別の DLL の同名メソッドやインターセプターはこの契約に含みません。

| 処理 | 適用条件 |
|---|---|
| 文字列 | 文字列同士の `+`、`==`、`!=`、`??`、`string.Empty`、`Length`、`IsNullOrEmpty`、`IsNullOrWhiteSpace`、文字列2～4個の `Concat` に対応します。数値の暗黙の書式化や `ToUpper()` は未確認です。 |
| 比較 | 文字列2個の `string.CompareOrdinal` と静的な `string.Equals`、および後者に `Ordinal` または `OrdinalIgnoreCase` を指定する呼び出しが対象です。 |
| 整数 | 同じ型の int または long に対する `Math.Min`、`Max`、`Abs`、`Clamp` を扱います。`Abs` は最小値を除外できないと PURE002 が出ます。int の場合は `Math.Abs((long)x)` で先に拡張できます。`Clamp` では定数のほか、比較・短絡評価・早期 return で `min <= max` を確認できます。 |

`dotnet_diagnostic.PURE003.severity = none` で診断を抑制しても、実装は未確認のままです。

## Invariants の規則を検査する

任意で Invariants と併用する[注文の例](examples/InvariantRules/Program.cs)では、数量と割引率の誤りを一度に返します。Quantity の `[Range(1, 100)]` が失敗しても、規則には 0 が渡ります。`[Pure]` を併記するとビルド時にこの規則を検査できます。数量が 0 以下なら報告を Range に任せます。正のときだけ単価の整数部分を求め、下限を 0 にした限度額と比較します。

```csharp
[Invariant(nameof(Amount), nameof(Quantity), nameof(Limit)), Pure]
private static bool Unit(int amount, int quantity, int limit) =>
    quantity <= 0 || amount / quantity <= Math.Max(0, limit);
```

`||` を `|` に変えると、数量が 0 でも除算を実行するため PURE002 が出ます。この例ではビルドエラーに設定しています。先ほどの手順で Purity をパッケージ化した後、リポジトリの同じディレクトリで実行します。

```sh
dotnet pack ../StructuralView/src/Immutive.Invariants -c Release -o ./bin/feed
dotnet restore examples/InvariantRules --source ./bin/feed
dotnet run --project examples/InvariantRules --no-restore
```

```text
RangeAttribute:Quantity / RangeAttribute:Discount
RangeAttribute:Quantity
Accepted
Unit:Amount,Quantity,Limit
```

## 別の DLL の処理を条件付きで信頼する

[税額と商品コードの例](examples/ExternalRules/App/Program.cs)では、[別 DLL](examples/ExternalRules/Vendor/Rules.cs) の2引数の税額計算だけを信頼します。税率を省略する版は可変の既定値を読むため対象外です。コード比較は2つの比較方法に限定します。

```csharp
using Immutive.Purity;
using Vendor;

[assembly: AssumePure(typeof(Pricing), nameof(Pricing.Tax), typeof(int), typeof(int))]
[assembly: AssumePureWhen(typeof(Codes), nameof(Codes.Match), typeof(string), typeof(string), typeof(CodeMode),
    WhenParameter = "mode", Is = CodeMode.Exact)]
[assembly: AssumePureWhen(typeof(Codes), nameof(Codes.Match), typeof(string), typeof(string), typeof(CodeMode),
    WhenParameter = "mode", Is = CodeMode.IgnoreCase)]

static class Rules
{
    [Pure]
    public static long Tax(int price, int rate) => Pricing.Tax(price, rate);

    [Pure]
    public static bool Matches(string a, string b, CodeMode mode) =>
        (mode == CodeMode.Exact || mode == CodeMode.IgnoreCase) && Codes.Match(a, b, mode);
}
```

単独パッケージを作ったディレクトリで実行します。Vendor 側に Purity は不要です。

```sh
dotnet restore examples/ExternalRules/App --source ./bin/feed
dotnet run --project examples/ExternalRules/App --no-restore
```

```text
Tax: 800 cents
Ignore case: True
Rejected culture mode: False
ArgumentOutOfRangeException: rate
```

- `Pricing.Tax(price)` に変えると、宣言と異なるオーバーロードなので PURE003 が出ます。比較方法の確認を外すと `Codes.Match(a, b, mode)` も PURE003 です。呼び出しの直前に値が確定する条件を置くか、許可した定数を渡します。
- 両属性とも利用側で、宣言型、メソッド名、すべての引数型を宣言順に指定します。引数の型を省けるのは引数なしの場合です。対象は別アセンブリにある公開された非ジェネリック型の、通常の公開静的メソッドです。引数は値渡し、戻り値も含めて下記のスカラー型に限ります。自分のソースや .NET 中核ライブラリの契約は上書きできません。
- `AssumePureWhen` は `WhenParameter` に実際の引数名、`Is` に同じ型の非 null 定数（bool、int、long、string、列挙型）を指定します。2つの条件を同時に要求するときは `AndParameter` と `AndIs` を追加します。別の候補は同じ引数名の組み合わせで宣言を繰り返します。たとえば無条件の宣言を外し、`(price, rate)` に `(100, 8)` と `(200, 10)` だけを許すと `Pricing.Tax(100, 10)` は未確認です。最初の組は `WhenParameter = "price", Is = 100, AndParameter = "rate", AndIs = 8` と指定します。引数名の集合の不一致、条件の重複、無条件宣言との混在はそのオーバーロードの宣言全体を無効にします。別名の局所変数や任意の式の等価性は推論しません。
- `mode is CodeMode.Exact or CodeMode.IgnoreCase` も使えます。省略された引数は呼び出し側で決まる既定値を検査します。メソッド内で対象の引数に代入したり、ラムダ式などが引数をキャプチャしたりすると、事前の条件判定は使いません。
- ヘルパーを経由する場合、PURE005 は検査対象のメソッド名に表示され、関連箇所に実際の呼び出しと宣言が含まれます。プロジェクト全体の結果はビルドで確認してください。
- **信頼する実装の確認は利用者の責任です。** 宣言は現在のコンパイルにだけ有効です。呼び出しの引数は検査しますが、外部の本体や初期化は検証しません。同じシグネチャで実装が変わっても検出できないので、依存先の更新時は再確認します。宣言が正しくても例外は伝播します。例では負の税率に対して元の引数名と発生元を確認しています。

## 不変なデータを使って注文を判定する

[注文の実行例](examples/SnapshotRules/Program.cs)では、明細の合計、在庫の確認、大口注文の判定、数量の制限を検査します。明細の `[Immutable]` は Immutive.Immutability にデータの検査を依頼し、`[Pure]` は Purity に計算の検査を依頼します。

```csharp
[Immutable, Pure]
public sealed record Line(int Price, int Quantity)
{
    public long Total() => (long)Price * Quantity;
}

public readonly record struct Stock(int Available)
{
    [Pure] public bool HasEnough(int quantity) => Available >= quantity;
}

public static class Orders
{
    [Pure]
    public static bool HasBulk(ImmutableArray<int> quantities, int minimum) =>
        !quantities.IsDefault && quantities.Any(x => x > minimum);

    [Pure]
    public static int Limit(int requested, int min, int max) =>
        min <= max ? Math.Clamp(requested, min, max) : 0;
}
```

Purity を先にパッケージ化し、同じディレクトリで実行します。Immutability はこの併用例で使用します。Purity 単独で readonly 構造体、LINQ、引数の関係を検査できます。

```sh
dotnet pack ../Immutability/src/Immutive.Immutability -c Release -o ./bin/feed
dotnet restore examples/SnapshotRules --source ./bin/feed
dotnet run --project examples/SnapshotRules --no-restore
```

```text
Total: 1200 cents
In stock: True
Bulk order: True
Limited quantity: 12
```

### どこに属性を付けるか

- 1つの計算には `[Pure]` を直接付けます。readonly 構造体、または読み取り専用のフィールドを持つ構造体の `readonly` メソッドを検査できます。たとえば `[Pure] public readonly int Age(int start) => Environment.TickCount - start;` では時計を読むため PURE001 が出ます。
- クラスや構造体に `[Pure]` を付けると、partial を含め、その型が直接宣言した通常のメソッド、インスタンスコンストラクター、実装を持つ getter を検査します。個別指定があっても同じ宣言は1回だけ検査します。入れ子の型や継承先には引き継ぎません。
- `[Immutable]` だけでは各メソッドの検査は始まりません。現在のコンパイルで定義した `[Immutable]` の付いた sealed クラスは、基底が object で、Purity が各フィールドの型と読み取り専用であることを確認できた場合に入力として使えます。参照型の引数は `s is not null` などで確認してからメンバーを読みます。検査を抑制したり `[AssumeImmutable]` を付けたりしても Purity の検査を省略できません。
- 例の `Line.Total` に `Environment.TickCount` を混ぜると PURE001 が出ます。明細に可変の配列を追加すると Immutability は IMM001 を出し、Purity はその明細を使う計算を未確認とします。価格や時刻は引数、複数の数量は `ImmutableArray<int>` で渡せます。

### LINQ とラムダ式

- `ImmutableArray<T>` や `ImmutableList<T>` の値渡し引数、再代入のないローカル変数、検査済みの読み取り専用フィールドや自動プロパティが対象です。同じ入力の初期化を確認し、`Where` や `Select` から `Any`、`All`、`Count`、`LongCount` で結果を得られます。上の例で `!quantities.IsDefault` を外すと PURE002 が出ます。
- その場で使う1引数のラムダ式では、外側のメソッドの変更されないスカラー引数や、宣言時に初期化して再代入しないスカラー変数を使えます。`minimum` を `Environment.TickCount` に変えると PURE001 が出ます。
- 単独のラムダ式も `Func<int, int> twice = [Pure] static (int x) => x * 2;` のように指定できます。捕捉した値が後で変わり得るため、外側の変数は引数にします。

## 計算とデータを既定で検査する

[注文の編集例](examples/DefaultRules/Program.cs)では、数量4個で保存した後に下書きを5個に変更しても、保存した金額は1,200セントのままです。今年の注文かどうかを判定するため、時計は呼び出し側で一度だけ読み、年を引数で渡します。

```csharp
using Model = Immutive.Immutability.ModelContracts;
using Immutive.Purity;

[assembly: PureByDefault]
[assembly: Model.ByDefault]

var draft = new Draft { Quantity = 4 };
var year = Clock.Year();
var saved = new Order(300, draft.Quantity, year);
draft.Quantity = 5;

Console.WriteLine($"Saved total: {saved.Total()} cents");
Console.WriteLine($"Edited quantity: {draft.Quantity}");
Console.WriteLine($"Current year: {saved.IsCurrent(year)}");

[Model.Mutable]
public sealed class Draft
{
    public int Quantity { get; set; }
}

public sealed record Order(int Price, int Quantity, int Year)
{
    public long Total() => (long)Price * Quantity;
    public bool IsCurrent(int year) => Year == year;
}

public static class Clock
{
    [Impure] public static int Year() => DateTime.UtcNow.Year;
}
```

Purity だけを使う場合は、using の後、型やトップレベルの文の前に `[assembly: PureByDefault]` を1回書きます。データの検査も既定で有効にするには Immutive.Immutability 1.1.0 と上記の別名、`[assembly: Model.ByDefault]` を追加します。併用時は先に Purity を更新してください。この版は Immutability 1.1.0 の生成する属性も認識します。Immutability を更新するときに旧指定の `[assembly: ImmutableByDefault]` と `[Mutable]` を上記の別名を使った指定に変更します。両方を使う例をこのディレクトリから実行できます。

```sh
dotnet pack src/Immutive.Purity -c Release -o ./bin/feed
dotnet pack ../Immutability/src/Immutive.Immutability -c Release -o ./bin/feed
dotnet restore examples/DefaultRules --source ./bin/feed
dotnet run --project examples/DefaultRules --no-restore
```

```text
Saved total: 1200 cents
Edited quantity: 5
Current year: True
```

### 検査する範囲と例外の指定

- メソッド、直接宣言した型、アセンブリの順に指定を探します。`[Impure]` の型の中でも、計算するメソッドに `[Pure]` を付けて検査できます。同じ宣言の `[Pure]` と `[Impure]` は競合します。入れ子の型には独自の指定とアセンブリの既定値が適用されます。
- `[PureByDefault]` はソースで宣言した通常メソッド、主コンストラクターを含むインスタンスコンストラクター、式やブロックで実装した getter を選びます。alpha.6 から更新すると、未使用の宣言でも新たにエラーが出る場合があります。自動 getter は個別に指定した場合に単独で検査し、読み出す側でも格納状態を調べます。入出力を行う Main には `[Impure]` を付けます。トップレベルの文、静的コンストラクター、setter、ローカル関数、ラムダ式、生成コードは既定の個別検査の対象外です。呼び出されたヘルパーや対応するラムダ式はたどります。
- 別ファイルに実装した `partial` プロパティでは、宣言側のプロパティや getter に `[Pure]` があれば実装側の式を検査します。生成ファイルでも明示指定は有効です。beta.7 では実装文書だけを求めた Roslyn の診断でも、たとえば `Environment.TickCount` に PURE001 が出ます。IDE での表示時期はホストによります。

- `[Impure]` は副作用を許す境界です。上の `IsCurrent` で `Year == Clock.Year()` と書くと PURE001 が出ます。呼び出し先が定数を返すだけでも同じです。型全体の `[Impure]` は自動プロパティの getter も含みます。計算が保存済みの値を使う型では、入出力を行うメソッドだけに付けます。既定検査では間接的な依存を呼び出し元の式に表示し、関連箇所に原因を残します。別 DLL のメタデータに残っている明示的な境界も尊重し、`AssumePure` で上書きできません。別 DLL の `[Pure]` だけでは外部実装を信頼しません。
- `[Model.Mutable]` は型自身の不変性検査を外します。その型を保存するモデルの検査や計算の検査は残ります。下書きから `[Model.Mutable]` を外すと、書き換え可能な Quantity に対して IMM001 が出ます。既定で検査する sealed クラスにも、Purity は明示的な `[Immutable]` と同じフィールド検査を行います。
- どちらの既定値も参照側のアセンブリには伝わりません。移行を取りやめる場合は該当するアセンブリ属性を外します。個別に付けた `[Pure]` や `[Immutable]` の検査は続きます。

## 値を組み立てて結果を読み出す

入会年と判定年の差が5以上なら対象とします。2018年に入会した人を2024年時点で判定するので、いつ実行しても差は6です。月日は使いません。この例は Purity 単独で動きます。

```csharp
using Immutive.Purity;

[assembly: PureByDefault]

var member = Membership.AsOf(2018, 2024);
Console.WriteLine($"Years: {member.Years}");
Console.WriteLine($"Eligible: {Membership.IsEligible(member)}");

public readonly struct Membership
{
    public Membership(int joinedYear, int currentYear)
    {
        JoinedYear = joinedYear;
        CurrentYear = currentYear;
    }

    public int JoinedYear { get; }
    public int CurrentYear { get; }
    public int Years => CurrentYear - JoinedYear;

    public static Membership AsOf(int joinedYear, int currentYear) => new(joinedYear, currentYear);
    public static bool IsEligible(Membership member) => member.Years >= 5;
}
```

```sh
dotnet pack src/Immutive.Purity -c Release -o ./bin/feed
dotnet restore examples/ConstructionRules --source ./bin/feed
dotnet run --project examples/ConstructionRules --no-restore
```

```text
Years: 6
Eligible: True
```

- コンストラクターの代入を `CurrentYear = DateTime.UtcNow.Year;` に変えると、時計を読む箇所と `AsOf` の `new` に PURE001 が出ます。判定年は呼び出し側から渡します。
- `Years` を `DateTime.UtcNow.Year - JoinedYear` に変えると、getter と `IsEligible` の読み出しに PURE001 が出ます。保存した `CurrentYear` を使うと同じ時点で判定できます。
- 検査を個別に選ぶ場合はコンストラクター、プロパティ、または `[Pure] get` のように getter に指定します。主コンストラクターには型宣言の前に `[method: Pure]` を付けます。`[Impure]` も同じ場所で使えます。getter、プロパティ、直接の宣言型、アセンブリの順で指定が優先されます。

### 生成時に確認すること

- 明示的な `new Membership(...)` と型を省略した `new(...)` のどちらでも、引数、コンストラクター本体、`this(...)` の委譲先、各 partial 宣言にあるインスタンスのフィールドとプロパティの初期化式を検査します。引数のない暗黙のクラスコンストラクターでも初期化式をたどります。初期化式の問題はコンストラクターまたは型の名前に表示し、関連箇所に原因を示します。構造体のゼロ初期化では初期化式は実行されません。
- readonly フィールドや自動プロパティへの自分自身の初期代入と、生成直後のオブジェクト初期化子による自動 `init` への代入を扱います。代入する式も検査します。外部の可変な静的フィールドへの書き込みは PURE001 です。独自の `init`、コレクション初期化子、未確認の基底型、ファイナライザーを持つ型は PURE003 の対象です。
- 検証したモデルと対応する `ImmutableArray<T>`、`ImmutableList<T>` はローカル変数や戻り値に使えます。独自の getter が配列を返せても、別々に読み出した配列が同一であることを前提に LINQ の事前判定を省略することはできません。参照型にはこのコンパイルの sealed クラスまたは sealed record と、前述の不変性の指定と格納状態の検査が必要です。生成のたびに参照は異なります。参照同一性に依存する比較は未確認です。結果を共有しても同じ振る舞いになるとは限りません。

### 型付きの判断結果を返す（beta.6）

たとえば `Decision<Order, SaveOrder>` で、次の注文と保存する内容を一緒に返せます。検査したい判断メソッドに `[Pure]` を付けます。保存処理自体は呼び出し側で行います。

- 同じコンパイルに定義した `readonly struct` が対象です。型引数が1〜8個で、外側にジェネリック型がない場合に、実際の型引数と内部の格納先を検査します。ファクトリから別の型へ型引数を直接渡す呼び出しや、その先のコンストラクターも調べます。構築中に時計を読めば PURE001 が出ます。
- 別 DLL 内の格納先や、未確定の型引数、可変な参照を確認できない場合は PURE003 が残ります。具体的な型での呼び出しが通っても、`[PureByDefault]` で型引数を固定せずにファクトリ自体を検査すると未確認になる場合があります。
- `default` が有効な判断結果かどうかは利用側で検査してください。純粋な処理でも例外は起こり得ます。検査できた送出の可能性は PURE002 で確認できます。

## 明細を更新して不変コレクションを返す

[ProjectionRules](examples/ProjectionRules/Program.cs) では、数量が正の明細だけを選び、各数量に 3 を加えた新しい明細を返します。元の注文は残ります。未初期化の入力を空の注文として扱うのは、この例での取り決めです。Purity 単体で実行できます。

```csharp
using System.Collections.Immutable;
using Immutive.Purity;

[assembly: PureByDefault]

var original = Orders.Sample();
var adjusted = Orders.Adjust(original, 3);
Console.WriteLine("Original: " + string.Join(", ", original.Select(x => $"{x.Code}={x.Quantity}")));
Console.WriteLine("Adjusted: " + string.Join(", ", adjusted.Select(x => $"{x.Code}={x.Quantity}")));
Console.WriteLine($"Default input: {Orders.Adjust(default, 3).Length} lines");

public readonly record struct Line(string Code, int Quantity);

public static class Orders
{
    public static ImmutableArray<Line> Sample() =>
        ImmutableArray.Create(new Line("A", 2), new Line("B", 0), new Line("C", 4));

    public static ImmutableArray<Line> Adjust(ImmutableArray<Line> lines, int extra) =>
        lines.IsDefaultOrEmpty ? ImmutableArray<Line>.Empty :
        lines.Where(line => line.Quantity > 0)
             .Select(line => line with { Quantity = line.Quantity + extra })
             .ToImmutableArray();
}
```

```sh
dotnet pack src/Immutive.Purity -c Release -o ./bin/feed
dotnet restore examples/ProjectionRules --source ./bin/feed
dotnet run --project examples/ProjectionRules --no-restore
```

```text
Original: A=2, B=0, C=4
Adjusted: A=5, C=7
Default input: 0 lines
```

### 不変コレクションとコピーの検査

| 操作 | 確認すること |
| --- | --- |
| `with` | 検査できる構造体の値をコピーし、自動 `init` への代入式を調べます。構造体のコンストラクターは通りません。参照型では前述の不変性の指定と格納状態を確認できる sealed record が対象です。独自のコピーコンストラクターをたどり、元のフィールド初期化式は再実行しません。独自の `init` は未確認です。 |
| 生成と更新 | 要素は対応するスカラーまたは検査済みのモデルです。`ImmutableArray` と `ImmutableList` の `Empty`、`Create`、`CreateRange`、`Add`、`AddRange`、`SetItem` の対応するオーバーロードを使えます。C# 12 以降では `ImmutableArray<int> next = [..items, 3];` のように検査できる不変コレクションを展開できます。 |
| 参照 | `default(ImmutableArray<T>)` は未初期化です。列挙や `Length` の前に `IsDefault`、先頭を読む前に `IsDefaultOrEmpty` で除外します。リストは null を除外し、先頭を読む前には `IsEmpty` も調べます。添字の範囲を確認できないと PURE002 が残ります。 |
| 実体化 | `Where`、`Select`、整数の `Skip` と `Take`、`Reverse()` や単純な `from … where … select` から `ToImmutableArray()` や `ToImmutableList()` へ直接つなぎます。`CreateRange` も検査できる列挙元を受け取れます。 |

alpha.7 からの移行時は診断の変化を確認してください。上の `extra` を投影の中で `Environment.TickCount` に置き換えると、その読み取りに PURE001 が出ます。`lines.IsDefaultOrEmpty` の分岐を外すと `lines` に PURE002 が出ます。この例の `default` 入力では実行時に `NullReferenceException` が発生します。パッケージ試験では例外の型と `Orders.Adjust` のフレームも確認します。

任意の `IEnumerable<T>`、配列や Span の持ち込み、ビルダー、添字付きラムダ、独自の比較、後で列挙する遅延結果は未確認です。PURE003 が出たら、例えば外部データの列挙を呼び出し側に移し、不変コレクションを渡してください。独自の getter は一度だけ読んでローカル変数に保存し、その変数を検査して使います。

## 1.0.0-beta.7 で日付別の配送数を集計する

[DeliveryRules](examples/DeliveryRules/Program.cs) は指定日の箱だけを選び、1箱を2個口として合計します。2月29日の3箱と2箱から10個口を得ます。翌日の4箱を除き、範囲外の添字には missing を返します。Purity 単体で実行できます。

```sh
dotnet pack src/Immutive.Purity -c Release -o ./bin/feed
dotnet restore examples/DeliveryRules --source ./bin/feed
dotnet run --project examples/DeliveryRules --no-restore
```

```csharp
using System.Collections.Immutable;
using Immutive.Purity;

[assembly: PureByDefault]

var day = new DateOnly(2028, 2, 29);
var jobs = ImmutableArray.Create(new Delivery(day, 3), new Delivery(day.AddDays(1), 4),
                                 new Delivery(day, 2));
Console.WriteLine($"Today: {Dispatch.Parcels(jobs, day)} parcels");
Console.WriteLine($"Label: {Dispatch.Label(jobs, 1)}");
Console.WriteLine($"Missing: {Dispatch.Label(jobs, 3)}");

public readonly record struct Delivery(DateOnly Day, int Boxes);

public static class Dispatch
{
    public static TResult Apply<T, TResult>(T item, Func<T, TResult> transform) => transform(item);

    public static long Parcels(ImmutableArray<Delivery> jobs, DateOnly day) =>
        jobs.IsDefault ? 0L : jobs.Where(job => job.Day == day)
            .Select(job => Apply(job.Boxes, static n => (long)n * 2))
            .Aggregate(0L, (total, count) => total + count);

    public static string Label(ImmutableArray<Delivery> jobs, int index)
    {
        if (jobs.IsDefault || index < 0 || index >= jobs.Length) return "missing";
        return jobs[index].Boxes switch { <= 0 => "empty", 1 => "single", _ => "batch" };
    }
}
```

```text
Today: 10 parcels
Label: batch
Missing: missing
```

### 検査する条件

- `Apply` は、検査する呼び出し側が対応する値と検査できる関数を渡すという条件で成立します。ソースがある静的なジェネリック関数で、型引数をそのまま扱い、関数引数を直接呼ぶ例が対象です。呼び出しごとに型と関数を検査します。上の `2` を `Environment.TickCount` に変えると PURE001 です。検査対象外の呼び出し側からの引数、関数の保存や返却、多相ディスパッチ全般は保証しません。
- 同じコレクションの長さと同じ添字の両端を調べます。`>=` を `>` に変えると末尾の次を読めるため PURE002 です。分岐、早期終了、整数の switch、限定したループ、再代入のないローカル変数、直接つながる `Where` から `Select` への条件を扱います。終了性は保証しません。
- `FirstOrDefault`、`Aggregate`、数値の `Sum`、`Min`、`Max` を扱います。整数の合計のあふれ、空かもしれない列への最小値・最大値や初期値なしの集約は PURE002 の対象です。例の集計は long の通常の加算です。業務上あふれを禁止する場合は別途上限を検証します。
- `ImmutableDictionary` と `ImmutableHashSet` の操作はスカラーを使い、`Empty` または対応する `Create` から既定の比較方法で構築した場合に限定します。外部の辞書や集合に持ち込まれた比較器は信頼しません。外に渡らないローカルの `StringBuilder` には限定した Append と ToString を使えます。

### beta.9 で送料を含む金額を検査する

[ShippingRules](examples/ShippingRules/Program.cs) は下書きの数量を変更しても、確定済みの数量で計算します。ローカルフィードから復元した後に `dotnet run --project examples/ShippingRules -c Release` を実行します。

```csharp
using Immutive.Purity;

var invoice = new Invoice(200, 3);
Console.WriteLine(invoice.Total(new Shipping(true)));
invoice.DraftUnits = 5;
Console.WriteLine(invoice.Total(new Shipping(false)));

sealed class Invoice(int price, int units)
{
    public int Price { get; } = price;
    public int Units { get; } = units;
    public int DraftUnits { get; set; }

    [Pure]
    public int Total(Shipping shipping) => Price * Units + shipping.Pick(Fees.Flat, 0);
}

readonly record struct Shipping(bool Required)
{
    public T Pick<T>(T charge, T none) => Required ? charge : none;
}

static class Fees
{
    public static readonly int Flat = Packing.Cost + 1;
}

static class Packing
{
    public static int Cost { get; } = 7;
}
```

1回目は送料8を加えます。2回目は元の3個を使い、送料を加えません。

```text
608
600
```

- `Invoice.Total` は同じコンパイルの非ジェネリックな sealed クラスで保存値を直接読みます。引数に対する一部の非仮想メソッドや getter にも対応します。実際の読み取り、null の可能性、呼び出した本体を検査します。他のフィールドは可変でも構いません。オブジェクト全体を返したりキャッシュしたりできる保証はありません。`Units` を `DraftUnits` に置き換えると可変状態を読み、PURE003 が出ます。
- `Shipping.Pick<T>` では検証済みの受信者と具体的な型引数を呼び出しごとに調べます。型引数をそのまま渡して対応する readonly struct を返す汎用ヘルパーもたどれます。自分自身の readonly struct を返す静的ファクトリでは、未確定の型引数を受け渡し、格納、null 検査に使えます。任意の型引数の不変性は保証しません。検査する呼び出し側では具体的な値の型を確認します。検査していない呼び出し元や一般の仮想呼び出しは保証外です。
- `Fees.Flat` は `Packing.Cost` に依存します。partial の別の宣言も含め、参照先のソース型ごとに暗黙の静的初期化を検査します。readonly フィールドや get 専用の自動プロパティを使う一部のスカラー式に対応します。同じ型の中では同じ部分宣言内で先に初期化した値だけを参照できます。明示的な静的コンストラクター、循環、未対応の呼び出し、例外の可能性がある初期化は未確認です。`7` を `Environment.TickCount` に変えると PURE003 が出ます。

### beta.9 からの更新

生成する属性5種と診断 ID 6種を維持しています。標準ライブラリと同名の自作関数などで、呼び出し先の本体まで検査できる場合があります。従来の PURE003 が副作用の PURE001、または例外の可能性を示す PURE002 に変わることがあります。PURE003 だけを抑制していたプロジェクトでは新たな診断が出ます。抑制設定を変更する前に対象の呼び出しを確認してください。PureByDefault では副作用はエラーです。

sealed レコードを受け取る小さな静的メソッドを経由して、読み取った値を追跡できます。一部の sealed ジェネリック型でも実際に読むメンバーを検査します。`StringComparer.Ordinal` と `StringComparer.OrdinalIgnoreCase` の文字列用 `Equals` にも対応します。静的初期化では一部の不変コレクションの `Empty` と引数を格納するだけのコンストラクターを検査できます。`EqualityComparer<T>.Default` を格納できても、その呼び出しの純粋性は別途検査が必要です。

### rc.1 からの更新

入力型全体を検査できない場合でも、通常のメソッドが値渡しの引数やインスタンスを使わず、明示的に null を許容するクラスまたはインターフェイスに対して `null` だけを返すことを確認できます。型初期化や引数の評価は検査します。sealed 型の判定と既定の分岐だけを使う一部の switch 式にも対応します。各分岐やガード内の処理は引き続き検査対象です。

コールバックの条件は、変更されない bool 引数に渡した定数と、そのまま転送する1段先までを対象にします。32引数を超える場合や、条件の探索が1,024ステップを超える場合は省略せずに検査します。

### ジェネリックメソッドを通して値を抽出する

[InvoiceRules](examples/InvoiceRules/Program.cs) は絞り込みと金額の計算を呼び出しごとに検査します。ローカルのパッケージ取得元を設定し、`dotnet run --project examples/InvoiceRules -c Release` で実行します。

```csharp
using System;
using System.Collections.Immutable;
using System.Linq;
using Immutive.Purity;

ImmutableArray<Line> order = [new(3, 60), new(1, 40), new(2, 50)];
Console.WriteLine(string.Join(", ", Totals.Invoice(order, 1)));
Console.WriteLine(Totals.Invoice(default, 1).Length);

readonly record struct Line(int Count, int Price);

static class Totals
{
    [Pure]
    public static ImmutableArray<int> Invoice(ImmutableArray<Line> items, int minimum) =>
        Project(items, line => line.Count > minimum, line => line.Count * line.Price);

    static ImmutableArray<R> Project<T, R>(ImmutableArray<T> items, Func<T, bool> keep, Func<T, R> select) =>
        items.IsDefault ? ImmutableArray<R>.Empty : items.Where(keep).Select(select).ToImmutableArray();
}
```

```text
180, 100
0
```

呼び出し側で2つの関数を検査します。ヘルパーは配列が既定値かどうかを確認して、結果を実体化してから返します。`line.Price` を `Environment.TickCount` に変更すると PURE001、既定値の検査を外すと PURE002 が出ます。他の呼び出しでも関数を個別に検査します。検査対象外の呼び出し元が副作用のある関数を渡す可能性は残ります。

`Project` のようなメソッドには、検証する呼び出し元から具体的な型引数と関数を渡すという条件があります。型引数に対応する値をそのまま転送することや、受け取った関数を変更せずに別の検査済みヘルパーで使うことができます。対応する LINQ では、インラインのラムダに加えて、同一コンパイルで署名が一致する静的メソッドグループも対象です。インスタンスメソッドのグループ、任意のデリゲートの保存、外部で作った関数の挙動は保証しません。

### 記録済みの値と時計を切り替える

[ReplayRules](examples/ReplayRules/Program.cs) では同じ汎用関数に記録値を返す処理と時計を読む処理を渡します。`dotnet run --project examples/ReplayRules -c Release` で記録値を確認できます。

```csharp
using System;
using Immutive.Purity;

Console.WriteLine(Sampling.Replay(120));

static class Sampling
{
    [Pure]
    public static int Replay(int saved) =>
        Pick(true, saved, value => value, _ => Environment.TickCount);

    static T Pick<T>(bool recorded, T input, Func<T, T> stored, Func<T, T> live) =>
        recorded ? stored(input) : live(input);
}
```

```text
120
```

`true` の呼び出しでは `live` が実行されないことを確認できます。`false` または `saved > 0` に変更すると、時計に到達し得るため PURE001 が出ます。rc.1 では両方のラムダを常に検査していました。

省けるのは、使用されないと確認できたインラインラムダの本体だけです。引数の評価、ヘルパー本体、呼び出し時の型はそれぞれ検査します。例えば引数の `saved` を `Environment.TickCount` に変えると、`true` のままでも PURE001 が出ます。条件や関数の利用箇所を追い切れない場合は、すべての関数が必要なものとして検査します。検査対象外の呼び出し元にはこの保証は及びません。

### 標準の値と外部の実装

- 符号付き・符号なしの8～64ビット整数、char、float、double、decimal、Math と MathF の一部、Ordinal 系の検索、固定カルチャーの一部の数値変換、DateOnly、TimeOnly、DateTime、DateTimeOffset、TimeSpan、Guid の値操作に対応します。Nullable、値タプル、KeyValuePair は要素も調べます。時刻、乱数、現在のカルチャーやローカルタイムゾーンに依存する処理を一括で許可しません。
- beta.8 では float と double の同じ型同士の `Equals` と引数なしの `GetHashCode()` を扱います。object、Nullable、インターフェイスを経由する呼び出しには適用しません。ハッシュ値の衝突はあり、プロセスをまたいだ安定性は保証しません。`new string(char, int)` の長さが 0～0x3FFFFFDF のコンパイル時定数でない場合、例外の可能性を PURE002 で知らせます。
- Roslyn が参照先のコンパイルを直接提供するときは、非ジェネリック型の公開静的メソッドと getter の本体を再検査できます。beta.8 では Purity 未導入の C# プロジェクトも、呼び出しごとに実装を検査します。導入済みの参照先ではメンバーや型に付けた `[Pure]` または参照先の `[assembly: PureByDefault]` で対象を選びます。引数は値渡しのスカラー型が対象です。戻り値はスカラー型または同期メソッドの void に限ります。元の解析上限の範囲でプロジェクト参照を最大3段までたどります。各依存先について、呼び出し元も同じコンパイルを直接参照していることが条件です。参照先の信頼宣言や診断の抑制は引き継ぎません。
- 参照先の非ジェネリック型で公開されている静的ジェネリックメソッドも、対応するスカラーの型引数と入出力なら、参照先のコンパイルで検査できます。型の制約や呼び出す実装を確定できない場合は未確認です。
- 例えば表示用ライブラリで PureByDefault を有効にし、`public static string Pressed(bool active) => active ? "true" : "false";` を公開すると、ソースを参照できる利用側で呼び出しを検査できます。実装を時計の読み取りに変更すると、利用側の呼び出し位置で PURE001 を報告します。DLL だけを参照するビルドでは PURE003 が残ることがあります。IDE とコマンドラインの参照形式を確認してください。ソース参照で従来の PURE003 が PURE001 に変わることがあります。PURE003 だけを抑制していた場合、検出された副作用が新たに報告されます。
- 検査範囲は選んだメソッドとそこからたどる呼び出しです。アセンブリの読み込み、モジュール初期化子、呼び出し前に動くコードは別に確認します。例えば、数値を2倍するだけのメソッドでも、モジュールの初期化時にログが書かれる場合があります。
- 通常のビルドでは ProjectReference でも DLL しか見えない場合があります。信頼できる実装 DLL を [CheckBody](tools/CheckBody/README.ja.md) で検査できます。対応する命令だけを使うメソッドに限り、確認した SHA-256 と `--assume` を渡すと署名とモジュール ID を固定した宣言を出力します。内容を確認して利用側に追加してください。使用時に PURE005、モジュール ID の不一致や参照専用 DLL では PURE004 が出ます。配布時のファイルは別途照合してください。
- CheckBody では同じ型で完結する静的ヘルパーや限定された静的初期化も調べます。別途 DLL を確認した結果が、通常のビルドで自動的に使われることはありません。
- 検討済みの実装 DLL に信頼を限定するには `dotnet run --file eng/ModuleId.cs -- path/to/Library.dll` でモジュール ID を読み、`AssumePure` または各 `AssumePureWhen` の末尾に `ModuleVersionId = "取得したGUID"` を追加します。参照専用 DLL や不一致は PURE004、信頼を使う呼び出しは PURE005 です。ID は実装の証明や署名ではありません。参照した実物と実行時の配布物は利用側でも照合してください。

### 外部の計算を使うときの判断

| 利用側から見えるもの | 診断と次の作業 |
|---|---|
| ソース本体、または Purity が扱う標準 API の契約 | 呼び出しと引数を検査します。PURE002 は例外の可能性を示し、副作用の検出とは別です。 |
| 未対応の DLL 参照だけ | PURE003 が残ります。外部の計算を検査対象の外で実行し、その結果を値として渡す方法があります。 |
| 確認した実装に対する有効な信頼宣言 | その仮定を使うと PURE005 が出ます。実装の更新時には再確認します。 |
| 固定したモジュール ID と異なる参照 | 宣言に PURE004 が出ます。他の根拠がなければ呼び出しは PURE003 に戻ります。 |

例えば `SyntaxFacts.GetKeywordKind(name)` の結果を判定に使うなら、呼び出し元で取得して `bool isKeyword` を渡せます。この場合、検査できるのは渡された値からの計算です。キーワード検索や実行時に読み込まれる DLL の同一性は保証しません。[実コードの測定](tests/Field/README.md)では、元の17件を維持し、外部への直接呼び出しの有無も分けて表示します。仮定と個別の DLL 検査は自動検証の成功件数に含めません。

### 既存コードへの導入

1. 個別の `[Pure]` から開始し、PURE003 で未確認の呼び出しを切り分けます。例外を許す計算では PURE002 を情報のまま残せます。
2. Roslyn の修正機能が使える環境では、`checked((long)(p * q))` のように int の積・和・差を long に明示変換する箇所で、計算前に long に広げる修正を選べます。従来のあふれ例外を必要とする場合は適用しません。個別にプレビューしてください。
3. 入出力の境界に `[Impure]` を付け、アセンブリ全体に `[PureByDefault]` を適用します。alpha.8 で未確認だったコードが、対応の拡大に伴い PURE001 や PURE002 に変わることがあります。設定とビルド結果を見直してください。

## 例外とスタックトレース

どの呼び出しでも、例外で呼び出し元へ制御が移る可能性を残します。PURE002 はコードからわかる原因を知らせます。引数だけに依存する計算で、意図して `throw new ArgumentOutOfRangeException(nameof(n))` と書く場合もあります。診断がなくても正常終了は保証されません。

Analyzer はメソッドをラップせず、例外の捕捉・再送出や結果のキャッシュも行いません。呼び出し側で元の例外とスタックを調べられます。実際に見えるフレームはインライン化などの影響を受けます。パッケージ試験ではメソッド、コンストラクター、getter のインライン化を止め、例外型、引数名、発生元のフレームを照合します。

System.Exception、InvalidOperationException、ArgumentException、ArgumentNullException、ArgumentOutOfRangeException、OverflowException、NotSupportedException、DivideByZeroException を、引数なしまたは文字列引数で直接生成して投げる場合に対応します。引数が3つの ArgumentOutOfRangeException では、実際の値に暗黙にボックス化されるスカラー値を指定できます。すべての引数式の副作用を検査します。その他の例外コンストラクター、例外処理、再送出は未確認です。

## 対応範囲と検証

- 通常のメソッド、インスタンスコンストラクター、プロパティ、getter、ラムダ式、クラス、構造体に `Immutive.Purity.PureAttribute` を付けます。同じ短い名前の別属性は対象外です。同じコンパイル内のヘルパーや対応する getter は属性がなくてもたどります。
- bool、前述の数値と標準型、string、列挙型、検証したモデルの戻り値、これらの型の値渡し引数と前述の入力に対応します。上記の範囲外のジェネリック型、循環を含むモデル、未対応のフィールドは未確認です。入力の検査では型、型引数とフィールドを合わせて256件まで調べます。局所変数、分岐、組み込みの算術を扱います。unchecked 演算はあふれても診断なしで値が折り返す場合があります。
- 未対応のシグネチャや外部実装、未対応の型初期化、再帰、解析の上限到達は PURE003 です。検査対象のメンバーやラムダ式ごとに演算4,096件、探索の深さ128段を上限とします。個々の事前判定は値渡し引数について、最大256ステップ、論理条件の深さ64まで調べます。条件を確認できない場合は診断が残ります。
- 診断の有無を判断に使う前に、解析が実行されており診断の抑制がないことを確認します。業務上の正しさやキャッシュの可否、評価順の変更までは保証しません。実行時の検証とテストは維持します。
- このディレクトリで `python3 -B eng/ci.py` を実行すると、診断、パッケージの内容、独立した利用側のビルドと動作を検査できます。Roslyn 4.14 以降を対象とします。同じ開発版を作り直して試す場合は新しい NuGet キャッシュを使います。

### beta.5 で入力の使い方を検査する

荷物の有無だけを調べるときは、配送ラベルが書き換え可能でも検査できます。
次の2つのメソッドには診断が出ません。

```csharp
using Immutive.Purity;

public sealed class Parcel { public string? Label { get; set; } }
public sealed record ShipmentId
{
    public ShipmentId(string text) => Text = text;
    public string Text { get; }
}

public static class Shipping
{
    [Pure] public static bool IsMissing(Parcel? parcel) => parcel is null;
    [Pure] public static string Label(ShipmentId? id) => id is null ? "" : id.Text;
}
```

- `IsMissing` を `parcel is null || parcel.Label is null` に変えると、可変な入力の読み取りが加わるため PURE003 が出ます。検査する値がラベルなら、呼び出し側で読み出した文字列を渡せます。取得回数と例外の発生順を保ってください。
- 戻り値が基本スカラーまたは void の通常メソッドで、値渡しの参照型引数を使わない場合、直接の null パターン、`ArgumentNullException.ThrowIfNull`、同じコンパイル内の sealed クラスとの型テストを扱います。インターフェイスへの型テストや独自の等価演算子は含みません。引数式は呼び出し側で検査します。インスタンスに触れない本体では、呼び出し対象の不変性を必要としません。
- `Label` は同じコンパイルの sealed record の get 専用自動プロパティをたどってスカラーを読みます。途中の null の可能性は PURE002 です。レコード全体の生成、返却、任意の getter の承認には使いません。型引数が決まったジェネリックな sealed クラスの読み取りでは、`[Immutable]` または `[assembly: Model.ByDefault]` と、型引数を適用した全格納フィールドの検査を必要とします。`[Model.Mutable]` を付けた型や、メモリ配置を属性で指定した型は対象外です。この追加の検査には呼び出し経路を含めて4,096の確認回数の上限があります。
- IDE で参照元の複数の呼び出しが同じ参照先プロジェクトを検査するとき、同一のコンパイルに限り宣言やセマンティックモデルを再利用します。診断、呼び出し経路、取り消しは個別に処理します。DLL だけの参照を検証済みにはしません。

### beta.5 で検査できるその他の計算

- まずは `[Pure] static void Require(int n, string name) { if (n < 0) throw new ArgumentOutOfRangeException(name, n, null); }` のような同期の入力検証から始めます。例外を投げる位置に PURE002 が付きます。実際の値を `Environment.TickCount` に置き換えると PURE001 になります。呼び出し側は診断を抑制せずに同じ検証を再利用でき、実行時には元の引数名、値、スタックトレースを確認できます。
- 戻り値が void の通常メソッドでも、入力、インスタンスメソッドの呼び出し対象、本体を検査します。非ジェネリックな静的メソッド `void Required(object? value, string name)` は `value is null` を検査できます。オブジェクトのメンバーを読むと未確認です。void のラムダや外部実装への仮定はこの拡張の対象外です。
- `ArgumentException.ThrowIfNullOrEmpty`、`ThrowIfNullOrWhiteSpace` や int と long に対する `ArgumentOutOfRangeException` の `ThrowIfNegative`、`ThrowIfLessThan` などの引数を調べ、PURE002 を残します。`typeof(T) == typeof(int)` や `!=` のような直接比較にも対応します。一般のリフレクションは未確認です。
- PURE003 に引数名 `entries` が出たら、計算に必要な件数や検査できるスナップショットだけを渡せるか確認します。列挙、独自の比較処理や書き込みは計算の外に分けます。呼び出し対象、戻り値、ジェネリック制約、仮想呼び出しが理由になる場合もあります。最初の指摘に対処したら本体を再検査します。

- コンストラクターで `(Id, Price, Quantity) = (id, price, quantity)` と書くと、自分の readonly フィールドや取得専用の自動プロパティに代入する値を検査します。検査できるモデルで、型が一致する2～7要素の平らなタプルを直接代入する場合が対象です。独自の setter、型変換、ユーザー定義の分解は対象外です。
- 数値の `value.ToString("0.##", CultureInfo.InvariantCulture)` はカルチャーが固定されています。書式の妥当性を確認できない場合は PURE002 が残ります。プロバイダーを省くと現在のカルチャーに依存する場合があります。
- UTF-8 のバイト数取得と `GetBytes(text)` の結果を byte で順に読むループに対応します。静的クラスが readonly フィールドを1つだけ持ち、標準の UTF8Encoding を真偽値リテラルの引数で直接初期化する場合に限定します。別の静的初期化、派生型、変更できる複製は未確認です。入力によって例外が出る可能性も残ります。
- 複数のファイルからヘルパーを呼ぶとき、同じコンパイルで最大8件の Roslyn の意味モデルを再利用します。編集後のコンパイルには引き継ぎません。解析の上限、呼び出し経路、信頼宣言の監査は起点ごとに管理します。

### v1 に向けた互換性と品質の確認

この開発候補では、属性の名前・引数・適用先と PURE001～PURE006 の ID・既定の重大度を互換性の基準として検査します。診断文の表現や解析の精度は変わり得ます。診断を機械処理するときは ID を使ってください。Roslyn のワークスペースに加え、Linux の VS Code と Microsoft 製 C# 拡張で、未保存の変更、取り消し、あふれの修正を自動検査しました。他の IDE は未確認です。

[実コードの集計](tests/Field/README.md)では、1つの PURE003 の背景にある複数の宣言上の条件を記録します。通常は無効です。Roslyn のグローバル設定で `immutive_purity_include_blockers = true` を設定すると、診断を受け取るツールが `Diagnostic.Properties["Immutive.Purity.Blockers"]` から追加情報を読めます。調査のためにメソッドの宣言を再検査します。メッセージ、重大度、位置は変えません。詳細情報のない診断もあります。

Linux のソース一式で、上のビルド後に `dotnet-coverage` 18.12.0 を用意し、`python3 -B eng/quality.py --package bin/feed/Immutive.Purity.1.0.0-rc.3.nupkg --out bin/quality` を実行すると、新しいフォルダーに品質記録を作成します。`index.html` から選定した計算の診断とビルド時間を確認できます。副作用を検証できた件数には PURE002 も含みます。測定の完了と目標の達成は別々に確認してください。

信頼できる手元のビルドを `--baseline /path/to/Immutive.Purity.1.0.0-rc.2.nupkg` で指定すると、未導入・rc.2・rc.3 の実行順を全6通りに入れ替えて比較します。呼び出し元が8か所と128か所の例に加え、受注プロジェクト LegacyOrders のコピーを測ります。受注例の3条件とも Immutability を使い、両版で既定の重大度を維持します。同じ既定指定を両版で認識するため、信頼できる Immutability 1.1.0 の DLL も `--companion /path/to/Immutive.Immutability.Analyzers.dll` で指定し、両方の測定結果で `legacy.immutability_sha256` の一致を確認してください。復元直後の初回と6組の再ビルドを分け、経過時間、CPU 時間、最大常駐メモリを記録します。Roslyn での診断時間とメモリ割り当ても初回と編集時に分けます。[実コードの選定条件](tests/Field/README.md) に従い、元の17件、追加例、外部に置いた仮定は分けて集計します。

品質記録の `census.json` には4製品の通常メソッドごとの診断が入ります。比較版を指定すると、同じ入力を照合して `baseline-census.json` も作成します。主な理由と重複する署名の特徴は別々に読んでください。意図的に入出力や状態変更を行うメソッドも含まれます。
