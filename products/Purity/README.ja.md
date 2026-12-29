# Immutive.Purity

C# の計算結果を変える隠れた入力を見つけます。検査を指定した関数が別の関数を通して可変の税率を読むと、読み取り箇所と呼び出し経路がわかります。

[English](README.md) ・ [実行例](examples/QuickStart/Program.cs)

## 計算を検査する

ソースから試せる開発版です。.NET SDK 10.0.405 と 11.0.101 を用意し、`products/Purity` でローカルパッケージを作って実行します。

```sh
dotnet pack src/Immutive.Purity -c Release -o ./bin/feed
dotnet restore examples/QuickStart --source ./bin/feed
dotnet run --project examples/QuickStart --no-restore
```

`Tax: 800 cents`、`Duration: 480 minutes`、`Name: Ada Lovelace`、`Code and unit check: True` が表示されます。別の C# プロジェクトでは、次の参照を ItemGroup に加え、ローカルのパッケージソースから復元します。Roslyn Analyzer と内部属性を生成する Source Generator が同梱されます。実行時の製品 DLL や他の Immutive 製品は不要です。

```xml
<PackageReference Include="Immutive.Purity" Version="0.1.0-alpha.3" PrivateAssets="all" />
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
| PURE001 | 警告 | 可変の静的フィールド、可変の静的自動プロパティ、時計などを参照しています。必要な時点の値を引数にし、書き込みは呼び出し側に移します。 |
| PURE002 | 情報 | 明示的な throw、算術例外、null 参照などで計算が中断する場合があります。int 同士の積は `checked((long)p * q)` で乗算前に拡張します。`checked((long)(p * q))` は拡張の前にあふれる可能性があります。 |
| PURE003 | 警告 | 純粋性を確認できません。表示されたシグネチャ、呼び出し先、演算を確認します。`Math.Sign(x)` などの外部呼び出しは未確認です。 |

指定したメソッドごとに PURE001、PURE003、PURE002 の優先順で1件を報告します。修正後に再ビルドして残る診断を確認します。情報レベルはコンソールに表示されない場合があります。3種類すべてをビルドの合格条件にするには、プロジェクトの `.editorconfig` に次を加えます。

```ini
[*.cs]
dotnet_diagnostic.PURE001.severity = error
dotnet_diagnostic.PURE002.severity = error
dotnet_diagnostic.PURE003.severity = error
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
| 整数 | 同じ型の int または long に対する `Math.Min`、`Max`、`Abs`、`Clamp` を扱います。`Abs` は最小値を除外できないと PURE002 が出ます。int の場合は `Math.Abs((long)x)` で先に拡張できます。`Clamp` は定数の下限が上限以下と分かる場合に限り、この診断を省きます。 |

`dotnet_diagnostic.PURE003.severity = none` で診断を抑制しても、実装は未確認のままです。利用者が任意の外部実装を信頼する属性はありません。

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

## 例外とスタックトレース

どの呼び出しでも、例外で呼び出し元へ制御が移る可能性を残します。PURE002 はコードからわかる原因を知らせます。引数だけに依存する計算で、意図して `throw new ArgumentOutOfRangeException(nameof(n))` と書く場合もあります。診断がなくても正常終了は保証されません。

Analyzer はメソッドをラップせず、例外の捕捉・再送出や結果のキャッシュも行いません。呼び出し側で元の例外とスタックを調べられます。実際に見えるフレームはインライン化などの影響を受けます。パッケージ試験では送出元のインライン化を止め、例外型、引数名、発生元のフレームを照合します。

System.Exception、InvalidOperationException、ArgumentException、ArgumentNullException、ArgumentOutOfRangeException、OverflowException、DivideByZeroException を、引数なしまたは定数文字列で直接生成して投げる場合に対応します。その他のコンストラクター、例外処理、再送出は未確認です。メッセージを組み立てる式に外部状態の参照があれば検査します。

## 対応範囲と検証

- 通常の静的メソッドに `Immutive.Purity.PureAttribute` を付けます。同じ短い名前の別属性は対象外です。同じコンパイル内のヘルパーや対応する getter は属性がなくてもたどります。
- bool、int、long、decimal、string、StringComparison の戻り値、これらの型の値渡し引数と、フィールドがこれらの型の位置指定 readonly record struct の引数に対応します。局所変数、分岐、組み込みの算術を扱います。unchecked 演算はあふれても診断なしで値が折り返す場合があります。
- 未対応のシグネチャや外部実装、型初期化、再帰、解析の上限到達は PURE003 です。指定したメソッドごとに演算4,096件、探索の深さ128段を上限とします。個々の事前判定は同じ値渡し引数について、最大256ステップ、論理条件の深さ64まで調べます。条件を確認できない場合は診断が残ります。
- 診断の有無を判断に使う前に、解析が実行されており診断の抑制がないことを確認します。業務上の正しさやキャッシュの可否、評価順の変更までは保証しません。実行時の検証とテストは維持します。
- このディレクトリで `python3 -B eng/ci.py` を実行すると、診断、パッケージの内容、独立した利用側のビルドと動作を検査できます。Roslyn 4.14 以降を対象とします。同じ開発版を作り直して試す場合は新しい NuGet キャッシュを使います。
