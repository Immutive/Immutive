# Immutive.Purity

Find the hidden input that changes a C# calculation. When a marked method reads a mutable tax rate through a helper, the diagnostic points to the read and names the call path.

[日本語](README.ja.md) · [QuickStart](examples/QuickStart/Program.cs)

## Check a calculation

This development build is available from source. From `products/Purity`, with .NET SDKs 10.0.405 and 11.0.101 installed, build a local package and run the example.

```sh
dotnet pack src/Immutive.Purity -c Release -o ./bin/feed
dotnet restore examples/QuickStart --source ./bin/feed
dotnet run --project examples/QuickStart --no-restore
```

The example prints `Tax: 800 cents`, `Duration: 480 minutes`, `Name: Ada Lovelace` and `Code and unit check: True`. For another C# project, restore from your local feed and include this reference in an ItemGroup. The package contains a Roslyn analyzer and a generator for an internal attribute. It adds no runtime DLL or dependency on other Immutive products.

```xml
<PackageReference Include="Immutive.Purity" Version="0.1.0-alpha.3" PrivateAssets="all" />
```

The price is in whole dollars and the rate is a whole percentage. Multiplying them gives cents. The first calculation reads mutable state. The second takes the rate as an argument.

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

## Read and fix diagnostics

| ID | Default | Meaning and next step |
|---|---|---|
| PURE001 | Warning | A mutable static field, mutable static auto-property or clock is accessed. Pass a snapshot as input and move writes to the caller. |
| PURE002 | Info | An explicit throw, arithmetic operation or null dereference may interrupt the calculation. For two int inputs, use `checked((long)p * q)` to widen before multiplication. Widening the result in `checked((long)(p * q))` is too late. |
| PURE003 | Warning | The analyzer cannot establish purity. Inspect the indicated signature, call or operation. External calls such as `Math.Sign(x)` remain unverified. |

Each marked method reports one finding, in priority order PURE001, PURE003, PURE002. Rebuild after a repair to uncover the next one. Informational diagnostics can be hidden in console output. To enforce all three during builds, use a project `.editorconfig`.

```ini
[*.cs]
dotnet_diagnostic.PURE001.severity = error
dotnet_diagnostic.PURE002.severity = error
dotnet_diagnostic.PURE003.severity = error
```

For signed division, excluding zero alone leaves the `MinValue / -1` case. For division and remainder, the analyzer recognizes a positive divisor when the same int or long parameter is tested in `q > 0 && p / q <= limit`, `q > 0 ? p / q : 0` or an early return such as `if (q <= 0) return false;` immediately before the final return. Choose the fallback that fits your rule. For rules allowing negative divisors, the analyzer also recognizes separate exclusions such as `q != 0 && q != -1`. More complex guards may still produce PURE002.

## Check strings and compound conditions

QuickStart joins names with `first + " " + last`. The order example rejects empty codes and checks the integer part of the unit price only for quantities from 1 to 100. A separate rule must report quantities outside that range.

```csharp
[Pure]
public static bool CodeAndUnitFit(string? code, int q, int amount) =>
    !string.IsNullOrEmpty(code) && code.Length <= 8 && (q < 1 || q > 100 || amount / q <= 100);

[Pure]
public static bool MatchesCode(string a, string b, StringComparison mode) =>
    (mode == StringComparison.Ordinal || mode == StringComparison.OrdinalIgnoreCase)
    && string.Equals(a, b, mode);
```

- `CodeAndUnitFit("PO-7", 2, 200)` returns true. Changing `&&` to `&` reads the length even for null. Replacing both quantity checks' `||` with `|` divides even at zero. Each edit causes PURE002. Use `code?.Length ?? 0` if a missing code should count as zero characters. A non-nullable annotation or `!` alone cannot rule out null.
- `MatchesCode("ab", "AB", StringComparison.OrdinalIgnoreCase)` returns true. This rule rejects other comparison modes outside the two ordinal options. Calling `string.Equals(a, b, mode)` without checking the mode produces PURE003 because the comparison can depend on the current culture. The analyzer checks each call separately.

## Trusted standard library operations

The analyzer checks the resolved .NET core library method and inspects its arguments. These contracts exclude namesakes in other DLLs and intercepted calls.

| Operation | Conditions |
|---|---|
| Strings | Supports string-only `+`, `==`, `!=`, `??`, `string.Empty`, `Length`, `IsNullOrEmpty`, `IsNullOrWhiteSpace` and `Concat` with two to four strings. Implicit numeric formatting and `ToUpper()` remain unverified. |
| Comparison | Supports two-string `string.CompareOrdinal` and static `string.Equals`. The latter also accepts a third argument proven to be `Ordinal` or `OrdinalIgnoreCase`. |
| Integers | Supports `Math.Min`, `Max`, `Abs` and `Clamp` on matching int or long inputs. `Abs` produces PURE002 if the minimum value is possible. For int, widen first with `Math.Abs((long)x)`. Only constant bounds with min <= max clear this diagnostic for `Clamp`. |

Setting `dotnet_diagnostic.PURE003.severity = none` suppresses that finding. The implementation remains unverified. This version has no user attribute for trusting arbitrary external implementations.

## Check an Invariants rule

The optional [order example](examples/InvariantRules/Program.cs) reports both bad quantity and bad discount in one call. A failed `[Range(1, 100)]` on Quantity still lets the rule receive zero. Add `[Pure]` to check the rule at build time. For nonpositive quantities, leave the error to Range. For positive quantities, compare the integer quotient with a limit of at least zero.

```csharp
[Invariant(nameof(Amount), nameof(Quantity), nameof(Limit)), Pure]
private static bool Unit(int amount, int quantity, int limit) =>
    quantity <= 0 || amount / quantity <= Math.Max(0, limit);
```

Changing `||` to `|` evaluates the division even at zero. This triggers PURE002, which the example treats as a build error. After packing Purity as above, run these commands from the same directory in the repository.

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

## Exceptions and stack traces

Allow for exceptional exits at every call. PURE002 highlights a visible cause. An intentional `throw new ArgumentOutOfRangeException(nameof(n))` can be appropriate even when the calculation depends only on its arguments. No diagnostic guarantees that execution will return normally.

The analyzer never wraps a method, catches or rethrows an exception, or caches a result. A caller can inspect the original exception and stack. Inlining and other runtime optimizations still affect which frames are visible. The package test disables inlining on the throwing method and checks the exception type, parameter name and frame.

The analyzer recognizes direct construction of System.Exception, InvalidOperationException, ArgumentException, ArgumentNullException, ArgumentOutOfRangeException, OverflowException and DivideByZeroException with no arguments or constant strings. Other constructors, handlers and rethrows are unverified. The analyzer still looks for hidden state in the message.

## Scope and verification

- Apply `Immutive.Purity.PureAttribute` to ordinary static methods. Other attributes with the same short name are ignored. The analyzer follows source helpers and supported getters in the current compilation even without the attribute.
- Supported results include bool, int, long, decimal, string and StringComparison. The analyzer accepts by-value scalar inputs and positional readonly record structs with scalar fields. It includes local variables, branching and built-in arithmetic. Unchecked overflow can wrap without a diagnostic.
- Unsupported signatures, unrecognized external implementations, type initialization, recursive calls and exhausted analysis budgets produce PURE003. The limit per marked method is 4,096 visited operations and 128 levels of traversal. Each guard check follows the same by-value parameter with a budget of 256 traversal steps and 64 levels of logical nesting. An unproved condition can leave a diagnostic.
- A clean result depends on running the analyzer without suppressions. It does not establish business correctness, justify caching or allow evaluation order to change. Keep runtime validation and tests.
- Run `python3 -B eng/ci.py` from this directory to check diagnostics, the package contents and isolated consumers. The package targets Roslyn 4.14 or later. Use a fresh NuGet cache when rebuilding the same development version.
