# Immutive.Purity

C# の計算結果を変える隠れた入力を見つけます。検査を指定した関数が別の関数を通して可変の税率を読むと、読み取り箇所と呼び出し経路がわかります。

[English](README.md) ・ [実行例](examples/QuickStart/Program.cs) ・ [アセンブリ全体で使う例](examples/DefaultRules/Program.cs)

## 計算を検査する

ソースから試せる開発版です。.NET SDK 10.0.405 と 11.0.101 を用意し、`products/Purity` でローカルパッケージを作って実行します。

```sh
dotnet pack src/Immutive.Purity -c Release -o ./bin/feed
dotnet restore examples/QuickStart --source ./bin/feed
dotnet run --project examples/QuickStart --no-restore
```

`Tax: 800 cents`、`Duration: 480 minutes`、`Name: Ada Lovelace`、`Code and unit check: True` が表示されます。別の C# プロジェクトでは、次の参照を ItemGroup に加え、ローカルのパッケージソースから復元します。Roslyn Analyzer と内部属性を生成する Source Generator が同梱されます。実行時の製品 DLL や他の Immutive 製品は不要です。

```xml
<PackageReference Include="Immutive.Purity" Version="0.1.0-alpha.6" PrivateAssets="all" />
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
| PURE001 | 警告 | `[Impure]` の呼び出し、可変の静的フィールドや自動プロパティ、時計へのアクセスなどがあります。必要な時点の値を引数にし、書き込みは呼び出し側に移します。 |
| PURE002 | 情報 | 明示的な throw、算術例外、null 参照などで計算が中断する場合があります。int 同士の積は `checked((long)p * q)` で乗算前に拡張します。`checked((long)(p * q))` は拡張の前にあふれる可能性があります。 |
| PURE003 | 警告 | 純粋性を確認できません。表示されたシグネチャ、呼び出し先、演算を確認します。`Math.Sign(x)` などの外部呼び出しは未確認です。 |
| PURE004 | 警告 | 信頼宣言を適用できません。メソッドの引数型と順序、条件の引数名と値の型、宣言の重複を確認します。 |
| PURE005 | 情報 | この呼び出しは利用者の信頼宣言に依存しています。関連箇所から宣言に戻り、実装が契約を守るか確認します。 |
| PURE006 | エラー | 同じ宣言に `[Pure]` と `[Impure]` があります。片方を外します。 |

`[assembly: PureByDefault]` を付けると PURE001、PURE003、PURE004 が既定でエラーになり、PURE002 と PURE005 は情報のままです。警告から始める場合は `.editorconfig` でルールごとに指定します。

指定したメソッドやラムダ式ごとに PURE001、PURE003、PURE002 の優先順で主な診断を1件報告します。修正後に再ビルドして残る診断を確認します。PURE004 は未使用の宣言にも出ます。PURE005 は検査でたどった該当の呼び出しに別途出ます。情報レベルはコンソールに表示されない場合があります。次の `.editorconfig` で問題をビルドエラーにできます。利用者の仮定に頼る呼び出しも禁止する場合は `dotnet_diagnostic.PURE005.severity = error` を追加します。

```ini
[*.cs]
dotnet_diagnostic.PURE001.severity = error
dotnet_diagnostic.PURE002.severity = error
dotnet_diagnostic.PURE003.severity = error
dotnet_diagnostic.PURE004.severity = error
```

符号付き整数の除算では、ゼロを除外しても `MinValue / -1` が残ります。除算と剰余では、同じ int または long 引数が正のときだけ計算する `q > 0 && p / q <= limit`、`q > 0 ? p / q : 0` や、最後の return の直前にある `if (q <= 0) return false;` を判別できます。正でないときに何を返すかは業務規則に合わせます。負の除数も使う場合は、例えば `q != 0 && q != -1` で危険な2値を除外した経路も判別できます。複雑な事前判定では PURE002 が残ることがあります。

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
- 計算をまとめたクラスや構造体には `[Pure]` を1つ付けます。partial を含め、その型が直接宣言した通常のメソッドをそれぞれ検査します。メソッドにも同じ属性があっても検査は1回です。コンストラクター、アクセサー、合成されたメソッド、入れ子の型、継承先は一括指定の対象外です。呼び出した getter やヘルパーは引き続きたどります。
- `[Immutable]` だけでは各メソッドの検査は始まりません。現在のコンパイルで定義した `[Immutable]` の付いた sealed クラスは、基底が object で、Purity が各フィールドの型と読み取り専用であることを確認できた場合に入力として使えます。参照型の引数は `s is not null` などで確認してからメンバーを読みます。検査を抑制したり `[AssumeImmutable]` を付けたりしても Purity の検査を省略できません。
- 例の `Line.Total` に `Environment.TickCount` を混ぜると PURE001 が出ます。明細に可変の配列を追加すると Immutability は IMM001 を出し、Purity はその明細を使う計算を未確認とします。価格や時刻は引数、複数の数量は `ImmutableArray<int>` で渡せます。

### LINQ とラムダ式

- `ImmutableArray<T>` の値渡し引数、または検査済みの `this` の読み取り専用フィールドや自動プロパティが対象です。初期化を確認したものと同じ配列から `Where` や `Select` をつなぎ、`Any`、`All`、`Count`、`LongCount` で結果を得る式が対象です。初期化前の配列を除く `!quantities.IsDefault` を外すと PURE002 が出ます。空の配列を受け付けないときは `!quantities.IsDefaultOrEmpty` が使えます。
- その場で実行される1引数のラムダ式では、変更されない外側のスカラー引数を使えます。`minimum` を `Environment.TickCount` に変えると PURE001 が出ます。任意の IEnumerable、捕捉した局所変数、外へ返す遅延クエリ、添字付きのオーバーロードは未確認です。
- 単独のラムダ式も `Func<int, int> twice = [Pure] static (int x) => x * 2;` のように指定できます。捕捉した値が後で変わり得るため、外側の変数は引数にします。

## 計算とデータを既定で検査する

[注文の編集例](examples/DefaultRules/Program.cs)では、数量4個で保存した後に下書きを5個に変更しても、保存した金額は1,200セントのままです。今年の注文かどうかを判定するため、時計は呼び出し側で一度だけ読み、年を引数で渡します。

```csharp
using Immutive.Immutability;
using Immutive.Purity;

[assembly: PureByDefault]
[assembly: ImmutableByDefault]

var draft = new Draft { Quantity = 4 };
var year = Clock.Year();
var saved = new Order(300, draft.Quantity, year);
draft.Quantity = 5;

Console.WriteLine($"Saved total: {saved.Total()} cents");
Console.WriteLine($"Edited quantity: {draft.Quantity}");
Console.WriteLine($"Current year: {saved.IsCurrent(year)}");

[Mutable]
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

Purity だけを使う場合は、using の後、型やトップレベルの文の前に `[assembly: PureByDefault]` を1回書きます。データの検査も既定で有効にするには Immutive.Immutability 1.1.0-alpha.1 と `[assembly: ImmutableByDefault]` を追加します。両方を使う例をこのディレクトリから実行できます。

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
- `[PureByDefault]` はソースで直接宣言した通常のメソッドを選びます。通常の Main で入出力を行う場合は `[Impure]` を付けます。トップレベルの文、コンストラクター、アクセサー、ローカル関数、ラムダ式、生成コードは既定の個別検査の対象外です。検査中の呼び出しでは生成されたヘルパーや getter、対応するラムダ式の本体もたどります。未対応の処理には PURE003 が出ます。
- `[Impure]` は副作用を許す境界です。上の `IsCurrent` で `Year == Clock.Year()` と書くと PURE001 が出ます。呼び出し先が定数を返すだけでも同じです。型全体の `[Impure]` は自動プロパティの getter も含みます。計算が保存済みの値を使う型では、入出力を行うメソッドだけに付けます。既定検査では間接的な依存を呼び出し元の式に表示し、関連箇所に原因を残します。別 DLL のメタデータに残っている明示的な境界も尊重し、`AssumePure` で上書きできません。別 DLL の `[Pure]` だけでは外部実装を信頼しません。
- `[Mutable]` は型自身の不変性検査を外します。その型を保存するモデルの検査や計算の検査は残ります。下書きから `[Mutable]` を外すと、書き換え可能な Quantity に対して IMM001 が出ます。既定で検査する sealed クラスにも、Purity は明示的な `[Immutable]` と同じフィールド検査を行います。
- どちらの既定値も参照側のアセンブリには伝わりません。移行を取りやめる場合は該当するアセンブリ属性を外します。個別に付けた `[Pure]` や `[Immutable]` の検査は続きます。

## 例外とスタックトレース

どの呼び出しでも、例外で呼び出し元へ制御が移る可能性を残します。PURE002 はコードからわかる原因を知らせます。引数だけに依存する計算で、意図して `throw new ArgumentOutOfRangeException(nameof(n))` と書く場合もあります。診断がなくても正常終了は保証されません。

Analyzer はメソッドをラップせず、例外の捕捉・再送出や結果のキャッシュも行いません。呼び出し側で元の例外とスタックを調べられます。実際に見えるフレームはインライン化などの影響を受けます。パッケージ試験では送出元のインライン化を止め、例外型、引数名、発生元のフレームを照合します。

System.Exception、InvalidOperationException、ArgumentException、ArgumentNullException、ArgumentOutOfRangeException、OverflowException、DivideByZeroException を、引数なしまたは定数文字列で直接生成して投げる場合に対応します。その他のコンストラクター、例外処理、再送出は未確認です。メッセージを組み立てる式に外部状態の参照があれば検査します。

## 対応範囲と検証

- 通常のメソッド、ラムダ式、クラス、構造体に `Immutive.Purity.PureAttribute` を付けます。同じ短い名前の別属性は対象外です。同じコンパイル内のヘルパーや対応する getter は属性がなくてもたどります。
- bool、int、long、decimal、string、列挙型の戻り値、これらの型の値渡し引数と前述の入力に対応します。ジェネリックや循環を含む独自の型、未対応のフィールドは未確認です。入力の検査では型とフィールドを合わせて256件まで調べます。局所変数、分岐、組み込みの算術を扱います。unchecked 演算はあふれても診断なしで値が折り返す場合があります。
- 未対応のシグネチャや外部実装、型初期化、再帰、解析の上限到達は PURE003 です。指定したメソッドやラムダ式ごとに演算4,096件、探索の深さ128段を上限とします。個々の事前判定は値渡し引数について、最大256ステップ、論理条件の深さ64まで調べます。条件を確認できない場合は診断が残ります。
- 診断の有無を判断に使う前に、解析が実行されており診断の抑制がないことを確認します。業務上の正しさやキャッシュの可否、評価順の変更までは保証しません。実行時の検証とテストは維持します。
- このディレクトリで `python3 -B eng/ci.py` を実行すると、診断、パッケージの内容、独立した利用側のビルドと動作を検査できます。Roslyn 4.14 以降を対象とします。同じ開発版を作り直して試す場合は新しい NuGet キャッシュを使います。
