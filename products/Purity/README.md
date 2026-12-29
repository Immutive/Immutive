# Immutive.Purity

Find the hidden input that changes a C# calculation. When a checked method reads a mutable tax rate through a helper, the diagnostic points to the read and names the call path.

[日本語](README.ja.md) · [QuickStart](examples/QuickStart/Program.cs) · [Assembly defaults](examples/DefaultRules/Program.cs) · [Constructing values](examples/ConstructionRules/Program.cs) · [Updating line items](examples/ProjectionRules/Program.cs)

## Check a calculation

This development build is available from source. From `products/Purity`, with .NET SDKs 10.0.405 and 11.0.101 installed, build a local package and run the example.

```sh
dotnet pack src/Immutive.Purity -c Release -o ./bin/feed
dotnet restore examples/QuickStart --source ./bin/feed
dotnet run --project examples/QuickStart --no-restore
```

The example prints `Tax: 800 cents`, `Duration: 480 minutes`, `Name: Ada Lovelace` and `Code and unit check: True`. For another C# project, restore from your local feed and include this reference in an ItemGroup. The package contains a Roslyn analyzer and a generator for internal attributes. It adds no runtime DLL or dependency on other Immutive products.

```xml
<PackageReference Include="Immutive.Purity" Version="0.1.0-alpha.8" PrivateAssets="all" />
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
| PURE001 | Warning | The calculation crosses an `[Impure]` boundary or accesses mutable static state or the clock. Pass a snapshot as input and move writes to the caller. |
| PURE002 | Info | An explicit throw, arithmetic operation or null dereference may interrupt the calculation. For two int inputs, use `checked((long)p * q)` to widen before multiplication. Widening the result in `checked((long)(p * q))` is too late. |
| PURE003 | Warning | The analyzer cannot establish purity. Inspect the indicated signature, call or operation. External calls such as `Math.Sign(x)` remain unverified. |
| PURE004 | Warning | An assumption is invalid. Check the exact parameter list, condition name, value type and duplicate declarations. |
| PURE005 | Info | This call relies on a consumer assumption. Follow the related locations to the declarations and check the implementation. |
| PURE006 | Error | Both `[Pure]` and `[Impure]` apply to the same declaration. Keep just one. |

Adding `[assembly: PureByDefault]` makes PURE001, PURE003 and PURE004 errors by default. PURE002 and PURE005 stay informational. To start with warnings, configure the individual rules in `.editorconfig`.

Each selected member or lambda reports one primary finding in priority order PURE001, PURE003, PURE002. Rebuild after a repair to uncover the next one. PURE004 also checks unused declarations. PURE005 reports each assumed call reached during inspection separately. Informational diagnostics can be hidden in console output. Use this project `.editorconfig` to fail builds on problems. Add `dotnet_diagnostic.PURE005.severity = error` to reject reliance on user assumptions too.

```ini
[*.cs]
dotnet_diagnostic.PURE001.severity = error
dotnet_diagnostic.PURE002.severity = error
dotnet_diagnostic.PURE003.severity = error
dotnet_diagnostic.PURE004.severity = error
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
| Integers | Supports `Math.Min`, `Max`, `Abs` and `Clamp` on matching int or long inputs. `Abs` produces PURE002 if the minimum value is possible. For int, widen first with `Math.Abs((long)x)`. For `Clamp`, establish `min <= max` with constants, a comparison, short-circuiting or an early return. |

Setting `dotnet_diagnostic.PURE003.severity = none` suppresses that finding. The implementation remains unverified.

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

## Trust specific calls into another DLL

The [tax and product code example](examples/ExternalRules/App/Program.cs) trusts the two-argument tax calculation in a [separate DLL](examples/ExternalRules/Vendor/Rules.cs). The one-argument overload reads a mutable default rate. The code comparison is trusted only for the two specified modes.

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

Run these commands from the directory where you packed Purity. The vendor library has no Purity dependency.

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

- Changing the call to `Pricing.Tax(price)` selects a different overload and produces PURE003. Removing the mode check also produces PURE003 on `Codes.Match(a, b, mode)`. Guard the call or pass an allowed constant.
- For both assembly attributes, specify the declaring type, method name and every parameter type in declaration order in the consumer. Omit the list only for a parameterless method. Targets are public ordinary static methods on public types in a separate assembly. Both the type and method must be non-generic. Parameters and results must be by-value scalars listed below. These declarations cannot override source inspection or core library contracts.
- For `AssumePureWhen`, set `WhenParameter` to the exact parameter name and `Is` to a non-null constant of the same type (bool, int, long, string or enum). To require two simultaneous conditions, add `AndParameter` and `AndIs`. Repeat declarations to specify alternatives using the same set of parameter names. For example, allowing the pairs `(price, rate) = (100, 8)` and `(200, 10)` leaves `Pricing.Tax(100, 10)` unverified. Use `WhenParameter = "price", Is = 100, AndParameter = "rate", AndIs = 8` for the first pair. Replace the unconditional declaration for that overload. Different parameter sets, duplicate conditions or mixed unconditional and conditional declarations invalidate the group. Local aliases and general expression equivalence are outside the guard analysis.
- You can also use `mode is CodeMode.Exact or CodeMode.IgnoreCase`. Omitted arguments are checked against the default value bound at the call site. A guard cannot establish a condition on a parameter written or captured anywhere in the method.
- When a helper makes the call, PURE005 appears on the marked method name. The related locations include the actual call and the declarations. Build the project for complete results.
- **Review the trusted implementation yourself.** Assumptions apply only in this compilation. The analyzer checks argument expressions but does not inspect the external body or type initialization. Recheck dependencies after updates because implementation changes can retain the same signature. Even correct assumptions allow exceptions. This example verifies the original parameter name and throwing frame for a negative rate.

## Checking orders with immutable inputs

The [order example](examples/SnapshotRules/Program.cs) checks a line total, stock availability, a bulk order and a quantity limit. On the line model, `[Immutable]` asks Immutive.Immutability to check stored data and `[Pure]` asks Purity to check the calculations.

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

Pack Purity first, then run these commands in the same directory. This example also uses Immutability. Purity alone can check readonly structs, LINQ and conditions relating arguments.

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

### Where to place the attribute

- Put `[Pure]` on a single calculation. This includes methods on readonly structs and `readonly` methods on structs with readonly fields. For example, `[Pure] public readonly int Age(int start) => Environment.TickCount - start;` produces PURE001 because it reads the clock.
- Put `[Pure]` on a class or struct to check its declared ordinary methods, instance constructors and getters with bodies across partial declarations. A member marked individually is still checked once. Nested and derived types have their own selection.
- `[Immutable]` alone does not select any calculations. A sealed class marked `[Immutable]` in this compilation can be an input if its direct base is object and Purity can check the type and readonly storage of every instance field. Guard reference inputs with a check such as `s is not null` before accessing a member. Suppressing diagnostics or adding `[AssumeImmutable]` does not bypass these checks.
- Reading `Environment.TickCount` in `Line.Total` produces PURE001. Adding a mutable array to the line produces IMM001 from Immutability and leaves the calculation unverified in Purity. Pass prices and times as arguments and use `ImmutableArray<int>` for quantities.

### LINQ and lambdas

- Start with a by-value `ImmutableArray<T>` or `ImmutableList<T>` parameter, a local assigned once, or a verified readonly field or automatic property. Check the same source you enumerate. You can chain `Where` and `Select` before `Any`, `All`, `Count` or `LongCount`. Removing `!quantities.IsDefault` in the example produces PURE002.
- Inline one-parameter lambdas in immediate queries can capture unchanged scalar parameters of the enclosing method and scalar locals initialized at declaration and never reassigned. Replacing `minimum` with `Environment.TickCount` produces PURE001.
- Check standalone lambdas with `Func<int, int> twice = [Pure] static (int x) => x * 2;`. Pass captured variables as parameters because their values could change before evaluation.

## Check calculations and data by default

In the [order editing example](examples/DefaultRules/Program.cs), the order saved with four items still costs 1,200 cents after the draft changes to five. To decide whether the order is current, the caller reads the clock once and passes the year to the calculation.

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

With Purity alone, place `[assembly: PureByDefault]` once after the using directives and before types or top-level statements. To enable data checks by default too, add Immutive.Immutability 1.1.0-alpha.1 and `[assembly: ImmutableByDefault]`. Run the combined example from this directory.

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

### Scope and exclusions

- The method takes precedence over its declaring type, then the assembly default. Mark an individual calculation `[Pure]` even inside an `[Impure]` type. The two attributes conflict on the same declaration. Nested types have their own settings and use the assembly default.
- `[PureByDefault]` selects source-declared ordinary methods, instance constructors including primary constructors, and expression or block getters. Upgrading from alpha.6 can reveal errors even in unused declarations. An automatic getter gets its own check only when marked individually. Reads also check its storage. Mark a regular Main method performing I/O with `[Impure]`. Top-level statements, static constructors, setters, local functions, lambdas and generated code are outside automatic selection. Calls still follow helpers and supported lambdas.
- `[Impure]` marks a boundary where effects are allowed. Changing Order.IsCurrent to use `Year == Clock.Year()` produces PURE001. Even a call that currently returns a constant is rejected. A type-wide `[Impure]` includes automatic getters. On data models, mark just the methods that perform I/O. With assembly checks enabled, an indirect dependency is reported at the calling expression with a related location pointing to the cause. An explicit boundary preserved in another assembly's metadata also applies and cannot be overridden by `AssumePure`. An external `[Pure]` marker alone does not grant trust.
- `[Mutable]` excludes the type itself from immutability checks. Models holding that type and calculations using it remain subject to checks. Remove `[Mutable]` from Draft and IMM001 reports the writable Quantity property. Purity applies the same field checks to a sealed class selected by default as to one marked `[Immutable]`.
- Neither assembly default flows to consumers. To revert a default, remove the corresponding assembly attribute. Individual `[Pure]` and `[Immutable]` checks still run.

## Build a value and read its result

A member qualifies when the assessment year minus the joining year is at least five. Assessing a 2018 membership as of 2024 gives six years whenever the code runs. This rule uses calendar years only. The example requires only Purity.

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

- Change the assignment in the constructor to `CurrentYear = DateTime.UtcNow.Year;`. PURE001 appears at the clock read and at `new` in `AsOf`. Pass the assessment year from the caller.
- Change the expression in `Years` to `DateTime.UtcNow.Year - JoinedYear`. PURE001 appears at the getter and the read in `IsEligible`. Use the stored `CurrentYear` for a consistent assessment date.
- To opt in individually, mark a constructor, a property or the getter itself with `[Pure]`, as in `[Pure] get`. Use `[method: Pure]` on the type declaration for its primary constructor. The same locations accept `[Impure]`. The getter takes precedence over the property, then the declaring type, then the assembly.

### What gets checked during construction

- Both `new Membership(...)` and target-typed `new(...)` check arguments, the constructor body, delegation via `this(...)`, and instance field and property initializers across partial declarations. Implicit parameterless class constructors also run initializers. Diagnostics for initializers point to the constructor or type name and link to the cause. Zero-initializing a struct skips them.
- A constructor can initialize its own readonly fields and automatic properties. An object initializer can assign an automatic `init` property on the fresh instance. The assigned expressions are checked too. Writing an external mutable static field produces PURE001. Custom `init` accessors, collection initializers, unverified base classes and types with finalizers remain unverified (PURE003).
- Verified models and supported `ImmutableArray<T>` and `ImmutableList<T>` values can be locals and results. A custom getter may return an array, but separate reads cannot be assumed to identify the same array for LINQ guards. Reference types require a sealed class or sealed record in this compilation, the immutability selection above and verified storage. Each allocation has a distinct identity. Comparisons that rely on reference identity remain unverified. Sharing the returned instance may change behavior.

## Return updated line items as an immutable collection

[ProjectionRules](examples/ProjectionRules/Program.cs) keeps lines with positive quantities and adds three to each quantity. The original order stays intact. This example treats an uninitialized input as an empty order. It uses Purity alone.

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

### What alpha.8 checks

| Operation | Scope |
| --- | --- |
| `with` | Copy a verified struct and check expressions assigned to automatic `init` properties. Struct copies skip constructors. For a sealed record class, the immutability selection and storage rules above apply. The analyzer follows an explicit copy constructor and skips the original field initializers. A custom `init` remains unverified. |
| Creation and updates | Use supported scalars or verified models as elements. Supported overloads include `Empty`, `Create`, `CreateRange`, `Add`, `AddRange` and `SetItem` on immutable arrays and lists. With C# 12 or later you can spread a verified immutable collection, as in `ImmutableArray<int> next = [..items, 3];`. |
| Reads | `default(ImmutableArray<T>)` is uninitialized. Guard with `IsDefault` before enumerating or reading `Length` and with `IsDefaultOrEmpty` before reading the first item. For lists, exclude null and check `IsEmpty` before reading the first item. An unproved index can still produce PURE002. |
| Materialization | Chain `Where`, `Select`, integer `Skip` and `Take`, `Reverse()` or a simple `from … where … select` directly into `ToImmutableArray()` or `ToImmutableList()`. You can also pass a verified sequence to `CreateRange`. |

Review diagnostic changes when upgrading from alpha.7. Replace `extra` inside the projection with `Environment.TickCount` to see PURE001 at the clock read. Remove the `lines.IsDefaultOrEmpty` branch to see PURE002 at `lines`. With this example's `default` input, the unguarded call throws a `NullReferenceException`. The package test checks the exception type and the `Orders.Adjust` frame.

Arbitrary `IEnumerable<T>` inputs, supplied arrays or spans, builders, indexed lambdas, custom comparers and escaping deferred results remain unverified. For PURE003, try enumerating external data at the caller and passing an immutable collection. Read a custom getter once into a local and check that same local before using it.

## Exceptions and stack traces

Allow for exceptional exits at every call. PURE002 highlights a visible cause. An intentional `throw new ArgumentOutOfRangeException(nameof(n))` can be appropriate even when the calculation depends only on its arguments. No diagnostic guarantees that execution will return normally.

The analyzer never wraps a method, catches or rethrows an exception, or caches a result. A caller can inspect the original exception and stack. Inlining and other runtime optimizations still affect which frames are visible. The package test disables inlining on the throwing method, constructor and getter and checks the exception type, parameter name and frame.

The analyzer recognizes direct construction of System.Exception, InvalidOperationException, ArgumentException, ArgumentNullException, ArgumentOutOfRangeException, OverflowException and DivideByZeroException with no arguments or constant strings. Other exception constructors, handlers and rethrows are unverified. The analyzer still looks for hidden state in the message.

## Scope and verification

- Apply `Immutive.Purity.PureAttribute` to ordinary methods, instance constructors, properties, getters, lambdas, classes or structs. Other attributes with the same short name are ignored. The analyzer follows source helpers and supported getters in the current compilation even without the attribute.
- Supported results include bool, int, long, decimal, string, enum types and verified models. The analyzer accepts by-value scalars and the inputs described above. Generic or cyclic models and unsupported field types remain unverified. The input check allows up to 256 model types and fields combined. It includes local variables, branching and built-in arithmetic. Unchecked overflow can wrap without a diagnostic.
- Unsupported signatures, unrecognized external implementations, type initialization, recursive calls and exhausted analysis budgets produce PURE003. The limit per selected member or lambda is 4,096 visited operations and 128 levels of traversal. Each guard check follows by-value parameters with a budget of 256 traversal steps and 64 levels of logical nesting. An unproved condition can leave a diagnostic.
- A clean result depends on running the analyzer without suppressions. It does not establish business correctness, justify caching or allow evaluation order to change. Keep runtime validation and tests.
- Run `python3 -B eng/ci.py` from this directory to check diagnostics, the package contents and isolated consumers. The package targets Roslyn 4.14 or later. Use a fresh NuGet cache when rebuilding the same development version.
