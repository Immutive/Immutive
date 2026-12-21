# Immutive.Invariants

Use the package on its own to keep invalid data out of immutable models. The .NET 10 library includes a C# source generator and analyzer. No schema, UI or runtime package dependency is required.

不変条件を満たす場合だけモデルを生成します。.NET 10 以降のモデル側でこのパッケージを参照してください。C# のソース生成器とアナライザーを同梱し、スキーマや UI に依存しません。

```csharp
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

if (Window.TryCreate(30, 20, out var window, out var errors))
    Console.WriteLine(window.End);
else
    Console.WriteLine(errors[0].Code); // Order

var valid = Window.Create(10, 20);

[GenerateInvariantFactory]
public sealed partial class Window
{
    [Range(0, 1000)]
    public int Start { get; }
    [Range(0, 1000)]
    public int End { get; }

    [Invariant(nameof(Start), nameof(End), Code = "Order")]
    private static bool Ordered(int start, int end) => start <= end;
}
```

Arguments follow property declaration order. Use named arguments when a mix-up would be costly. A failed `TryCreate` returns false, a null model and all applicable violations. Each violation has a code and property names. `Create` throws `InvariantException` with the same violations. To change one value, pass all values through the factory again. Rules must be pure, deterministic and safe for all inputs, including values outside individual ranges.

引数はプロパティの宣言順です。取り違えやすい場合は名前付き引数を使います。`TryCreate` は失敗時に false、null、判定可能な全違反のコードと対象名を返します。`Create` は同じ違反を含む `InvariantException` を送出します。部分更新も全項目をファクトリに渡します。規則は副作用を持たせず、範囲外の値でも例外を送出せずに判定してください。

## Supported models / 対象モデル

- **INV001** — One top-level, non-generic, sealed partial class or non-positional record. Use public get-only auto-properties without initializers. Only the type is `partial`. The generator owns the private constructor. 単一宣言の型が対象です。型にだけ `partial` を付け、プロパティは初期値のない get 専用の自動プロパティにします。継承、追加コンストラクタ、可変状態、init、set は使用できません。
- **INV002** — Declare at least one uniquely named static bool rule or inclusive `Range(int, int)` on an int property. Each argument matches a distinct property by position and type. Other validation attributes are rejected. 静的規則の引数は属性に列挙したプロパティの順序・型に合わせます。対応しない検証属性は診断します。
- **INV003** — Call the factory even inside the type. 型の内部でもコンストラクタを直接呼び出せません。

Supported values are bool, char, signed and unsigned 8/16/32/64-bit integers, float, double, decimal, string and string?. A null string requires string?. An unexpected null produces `RequiredAttribute` and defers rules that need that input. The checks assume ordinary C# with analyzers enabled. They cannot prevent reflection, unsafe code or suppressed diagnostics.

値には上記の組み込み型を使います。null を許可する文字列には string? を指定してください。非許容の null は `RequiredAttribute` 違反となり、その値を必要とする規則のみ保留します。Reflection、unsafe、診断の抑止による迂回は保証対象外です。
