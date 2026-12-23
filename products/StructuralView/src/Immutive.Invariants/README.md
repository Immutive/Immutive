# Immutive.Invariants

Use the package on its own to keep invalid data out of immutable models. The .NET 10 library includes a C# source generator and analyzer. No schema, UI or runtime package dependency is required.

不変条件を満たす場合だけモデルを生成します。.NET 10 以降のモデル側でこのパッケージを参照してください。C# のソース生成器とアナライザーを同梱し、スキーマや UI に依存しません。

[Quality reports](https://immutive.github.io/Immutive/StructuralView/invariants/#quality) · [品質報告](https://immutive.github.io/Immutive/StructuralView/ja/invariants/#quality)

Select the exact package version to check tested scenarios and build cost. The development page covers candidates only. 対象の版を選ぶと検査範囲とビルド負担を確認できます。開発版の結果は配布版に適用しません。

Keep the end at 20 minutes. Changing the start from 10 to 30 puts it after the end, which violates the rule.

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

The second start time exceeds the end, so the factory reports `Order`.

2 回目は開始が終了を超えるため、ファクトリが `Order` を返します。

Arguments follow property declaration order. Use named arguments when a mix-up would be costly. A failed `TryCreate` returns false, a null model and all applicable violations. Each violation has a code and property names. `Create` throws `InvariantException` with the same violations. To change one value, pass all values through the factory again. Rules must be pure, deterministic and safe for all inputs, including values outside individual ranges.

引数はプロパティの宣言順です。取り違えやすい場合は名前付き引数を使います。`TryCreate` は失敗時に false、null、判定可能な全違反のコードと対象名を返します。`Create` は同じ違反を含む `InvariantException` を送出します。部分更新も全項目をファクトリに渡します。規則は副作用を持たせず、範囲外の値でも例外を送出せずに判定してください。

## Translate a violation / 違反の文言を翻訳する

For the example above, use `[GenerateInvariantFactory(ResourceType = typeof(Text))]` on `Window`. Declare `internal sealed class Text;` in your project's root namespace. Add `Window_Order` to `Text.resx` and `Text.ja.resx` in the project root. Add the excerpt below at the end of `Main` to translate the same violations without running the rules again.

上の例で `Window` に `[GenerateInvariantFactory(ResourceType = typeof(Text))]` を指定します。ルート名前空間で `internal sealed class Text;` を宣言し、プロジェクト直下の `Text.resx` と `Text.ja.resx` に `Window_Order` を登録します。次の抜粋を `Main` の末尾に追加します。同じ違反を再判定せずに翻訳できます。

```csharp
foreach (var error in errors)
{
    Console.WriteLine(error.GetMessage(System.Globalization.CultureInfo.GetCultureInfo("en-US")));
    Console.WriteLine(error.GetMessage(System.Globalization.CultureInfo.GetCultureInfo("ja-JP")));
}
```

| Key / キー | Text.resx | Text.ja.resx |
|---|---|---|
| `Window_Order` | End cannot be earlier than start. | 終了時刻を開始時刻以降にしてください。 |
| `Window_Start` | Start time | 開始時刻 |
| `Window_End` | End time | 終了時刻 |
| `Range` | {0} must be between {1} and {2}. | {0}は{1}～{2}の範囲で指定してください。 |
| `Window_Range` | {0} must be between {1} and {2} minutes. | {0}は{1}～{2}分で指定してください。 |
| `Window_Start_Range` | Choose a start time between {1} and {2} minutes. | 開始時刻は{1}～{2}分で指定してください。 |

Select the first nonblank entry in the neutral .resx in field, model, shared order. Translate that key in every language. ResourceManager searches parent cultures and the default resources for that key only.

既定の .resx で項目、モデル、共通の順に最初の空白でない文言のキーを選びます。翻訳は同じキーで登録します。未訳なら ResourceManager が同じキーで親言語、既定言語を検索します。

`Required` follows the same order. Both templates take the field label `{0}`. `Range` also takes the lower and upper bounds `{1}` and `{2}`. A custom rule uses literal text from `Type_Member_Code` → `Type_Code` → `Code` for one member and `Type_Code` → `Code` for several. Missing messages and malformed templates fall back to the violation code. For `Create`, call `GetMessage` on each item in `InvariantException.Violations`.

`Required` も同じ順に探します。どちらの書式も `{0}` は項目の表示名です。`Range` には下限 `{1}` と上限 `{2}` も渡ります。独自規則は 1 項目なら `Type_Member_Code` → `Type_Code` → `Code`、複数項目なら `Type_Code` → `Code` の順で探し、波括弧もそのまま表示します。文言が見つからない場合や書式に誤りがある場合は違反コードを返します。`Create` の失敗時は `InvariantException.Violations` の各要素で `GetMessage` を呼びます。

StructuralView users can share these resources with Validation and Editing via `[StructureDisplayResource(typeof(Text))]` on the model. If you specify both attributes, use the same resource type. Define warnings in Validation.

StructuralView ではモデルの `[StructureDisplayResource(typeof(Text))]` で Validation・Editing と同じリソースを使えます。両方の属性で指定する場合は同じリソース型にします。警告は Validation で定義します。

## Supported models / 対象モデル

- **INV001** — One top-level, non-generic, sealed partial class or non-positional record. Use public get-only auto-properties without initializers. Only the type is `partial`. The generator owns the private constructor. 単一宣言の型が対象です。型にだけ `partial` を付け、プロパティは初期値のない get 専用の自動プロパティにします。継承、追加コンストラクタ、可変状態、init、set は使用できません。
- **INV002** — Declare at least one uniquely named static bool rule or inclusive `Range(int, int)` on an `int` or `int?` property. Each argument matches a distinct property by position and type. Other validation attributes are rejected. 静的規則の引数は属性に列挙したプロパティの順序・型に合わせます。両端を含む `Range(int, int)` は `int` と `int?` で使えます。ほかの検証属性は診断します。
- **INV003** — Call the factory even inside the type. 型の内部でもコンストラクタを直接呼び出せません。

Supported values are bool, char, signed and unsigned 8/16/32/64-bit integers, float, double, decimal, DateOnly, TimeOnly, DateTime, DateTimeOffset, TimeSpan, Guid, enums, their nullable forms, string and string?. The factory passes values directly to your rule, including null for optional inputs and unnamed enum values. Check allowed codes or flag combinations in the rule. Range accepts null on int?. A null for string produces `RequiredAttribute` and defers rules that need that input. The checks assume ordinary C# with analyzers enabled. They cannot prevent reflection, unsafe code or suppressed diagnostics.

上記の値型とその null 許容型、string、string? を使えます。省略した値の null や列挙型の未定義値もそのまま規則に渡すので、許可する値やフラグの組み合わせを規則で判定します。int? の Range は null を許可します。string に null を渡すと `RequiredAttribute` 違反となり、その値を必要とする規則のみ保留します。Reflection、unsafe、診断の抑止による迂回は保証対象外です。
