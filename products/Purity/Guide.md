# Immutive.Purity examples and analysis limits

[日本語](Guide.ja.md) · [Get started](README.md) · [Attributes and diagnostics](API.md)

Run the commands from `products/Purity` or from the sample bundle. Start by preparing `bin/feed` as described in [Get started](README.md). Commands that build a sibling product or run the quality checks require a full checkout. In the bundle you can skip the pack commands and use the supplied packages.

| Goal | Examples |
|---|---|
| Find external inputs even in unverified code | [Follow a call](#find-a-hidden-input-in-a-helper) · [Check an existing calculation](#catch-effects-in-unverified-code) |
| Check a data transformation | [Strings](#check-strings-and-compound-conditions) · [Construction](#build-a-value-and-read-its-result) · [Immutable collections](#return-updated-line-items-as-an-immutable-collection) |
| Use another library | [Trust a specific call](#trust-specific-calls-into-another-dll) · [Invariants](#check-an-invariants-rule) · [Immutability](#check-calculations-and-data-by-default) |
| Review the guarantees | [Exceptions](#exceptions-and-stack-traces) · [Limits](#scope-and-verification) · [Upgrade notes](#upgrade-notes) |

## Find a hidden input in a helper

The QuickStart program uses explicit inputs. Restore it and run it to see four results.

```sh
dotnet restore examples/QuickStart --source ./bin/feed
dotnet run --project examples/QuickStart --no-restore
```

The output is `Tax: 800 cents`, `Duration: 480 minutes`, `Name: Ada Lovelace`, `Code and unit check: True`.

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

## Catch effects in unverified code

Use the [gradual adoption settings](README.md#choose-what-should-stop-a-build) in `.editorconfig` to stop on detected effects while leaving unverified code as a suggestion.

Suppose an existing pricing API reads the order amount through an interface. Build both calculations in one file.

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

- Even with an unverified input, `Quote` reports PURE001 at `System.DateTime.Today` and fails the build.
- In `GivenDay`, the caller supplies the day, removing the dependency on the clock. PURE003 remains for the unverified input. Removing `Quote` lets this profile build. Replacing `IOrder order` with `int cents` and `order.Cents` with `cents` also clears PURE003 in this example.

Checks cover reachable clocks and GUIDs, shared state, direct writes to caller arrays or fields, `Console.WriteLine`, `File.WriteAllText`, environment variables and `Random.Shared`, among others. Some invoked local functions and lambdas in stable locals are followed. Built-in short circuits, constant branches and some unreachable statements exclude effects that cannot run. A plain property assignment checks the setter.

Aliases, runtime dispatch, deferred callbacks, filters and control flow are only partially covered. An `out` result or parameter update inside a helper can remain unverified. Repeated calls to the same helper may share one finding. Analysis limits can hide later effects. Calls omitted by `ConditionalAttribute` also omit argument evaluation. Absence of PURE001 alone cannot establish purity. Make PURE003 an error when verification is required.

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
| Strings | Supports string-only `+`, `==`, `!=`, `??`, `string.Empty`, `Length`, `IsNullOrEmpty`, `IsNullOrWhiteSpace` and `Concat` with two to four strings. `ToUpper()` depends on the current culture and produces PURE001. Use `ToUpperInvariant()` when that matches your requirements. Implicit numeric formatting can remain unverified. |
| Comparison | Supports two-string `string.CompareOrdinal` and static `string.Equals`. The third argument of `string.Equals` can select an ordinal or invariant comparison. Current culture introduces an ambient input. |
| Integers | Supports `Math.Min`, `Max`, `Abs` and `Clamp` on matching int or long inputs. `Abs` produces PURE002 if the minimum value is possible. For int, widen first with `Math.Abs((long)x)`. For `Clamp`, establish `min <= max` with constants, a comparison, short-circuiting or an early return. |

Setting `dotnet_diagnostic.PURE003.severity = none` suppresses that finding. The implementation remains unverified.

## Check an Invariants rule

The optional order example reports both bad quantity and bad discount in one call. A failed `[Range(1, 100)]` on Quantity still lets the rule receive zero. Add `[Pure]` to check the rule at build time. For nonpositive quantities, leave the error to Range. For positive quantities, compare the integer quotient with a limit of at least zero.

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

The tax and product code example trusts the two-argument tax calculation in a separate DLL (`examples/ExternalRules/Vendor/Rules.cs`). The one-argument overload reads a mutable default rate. The code comparison is trusted only for the two specified modes.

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
- For `AssumePureWhen`, set `WhenParameter` to the exact parameter name and `Is` to a non-null constant of the same type (`bool`, an 8–64 bit integer, `char`, `string` or an enum, see [condition values](API.md#limit-trust-in-external-implementations)). To require two simultaneous conditions, add `AndParameter` and `AndIs`. Repeat declarations to specify alternatives using the same set of parameter names. For example, allowing the pairs `(price, rate) = (100, 8)` and `(200, 10)` leaves `Pricing.Tax(100, 10)` unverified. Use `WhenParameter = "price", Is = 100, AndParameter = "rate", AndIs = 8` for the first pair. Replace the unconditional declaration for that overload. Different parameter sets, duplicate conditions or mixed unconditional and conditional declarations invalidate the group. Local aliases and general expression equivalence are outside the guard analysis.
- You can also use `mode is CodeMode.Exact or CodeMode.IgnoreCase`. Omitted arguments are checked against the default value bound at the call site. A guard cannot establish a condition on a parameter written or captured anywhere in the method.
- When a helper makes the call, PURE005 appears on the marked method name. The related locations include the actual call and the declarations. Build the project for complete results.
- **Review the trusted implementation yourself.** Assumptions apply only in this compilation. The analyzer checks argument expressions but does not inspect the external body or type initialization. Recheck dependencies after updates because implementation changes can retain the same signature. Even correct assumptions allow exceptions. This example verifies the original parameter name and throwing frame for a negative rate.

## Checking orders with immutable inputs

The order example checks a line total, stock availability, a bulk order and a quantity limit. On the line model, `[Immutable]` asks Immutive.Immutability to check stored data and `[Pure]` asks Purity to check the calculations.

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

In the order editing example, the order saved with four items still costs 1,200 cents after the draft changes to five. To decide whether the order is current, the caller reads the clock once and passes the year to the calculation.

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

With Purity alone, place `[assembly: PureByDefault]` once after the using directives and before types or top-level statements. To enable data checks by default too, add Immutive.Immutability 1.1.0 and use the namespace alias and `[assembly: Model.ByDefault]` above. When migrating both packages, update Purity first. This version also recognizes the markers generated by Immutability 1.1.0. Replace its `[assembly: ImmutableByDefault]` and `[Mutable]` with the qualified forms when updating Immutability. Run the combined example from this directory.

```sh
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
- `[PureByDefault]` selects source-declared ordinary methods, instance constructors including primary constructors, and expression or block getters. This can reveal errors even in unused declarations. An automatic getter gets its own check only when marked individually. Reads also check its storage. Mark a regular Main method performing I/O with `[Impure]`. Top-level statements, static constructors, setters, local functions, lambdas and generated code are outside automatic selection. Calls still follow helpers and supported lambdas.
- On a `partial` property split across files, `[Pure]` on the defining property or its getter also checks the implementation, even in a generated file. A Roslyn diagnostic request for just the implementation document reports PURE001 on reads such as `Environment.TickCount`. The editor controls when it displays diagnostics.

- `[Impure]` marks a boundary where effects are allowed. Changing Order.IsCurrent to use `Year == Clock.Year()` produces PURE001. Even a call that currently returns a constant is rejected. A type-wide `[Impure]` includes automatic getters. On data models, mark just the methods that perform I/O. With assembly checks enabled, an indirect dependency is reported at the calling expression with a related location pointing to the cause. An explicit boundary preserved in another assembly's metadata also applies and cannot be overridden by `AssumePure`. An external `[Pure]` marker alone does not grant trust.
- `[Model.Mutable]` excludes the type itself from immutability checks. Models holding that type and calculations using it remain subject to checks. Remove `[Model.Mutable]` from Draft and IMM001 reports the writable Quantity property. Purity applies the same field checks to a sealed class selected by default as to one marked `[Immutable]`.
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

### Return a typed decision

For example, a method returning `Decision<Order, SaveOrder>` can describe both the next order and the change to save. Mark the decision method with `[Pure]`. Let the caller perform the write.

- For a `readonly struct` defined in this compilation with one to eight type arguments and no enclosing generic type, Purity checks the actual type arguments and the stored values. It can follow a factory that forwards its type arguments directly to another type and inspect the constructor it invokes. Reading a clock during construction produces PURE001.
- Unavailable storage in a separate DLL, unresolved type arguments and mutable references can still produce PURE003. A call with concrete arguments can pass even when checking the generic factory itself under `[PureByDefault]` remains inconclusive.
- Check whether `default` is a valid decision in your application. A pure operation can still throw. Enable PURE002 to see potential exceptions the analyzer can identify.

## Return updated line items as an immutable collection

`ProjectionRules` keeps lines with positive quantities and adds three to each quantity. The original order stays intact. This example treats an uninitialized input as an empty order. It uses Purity alone.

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
dotnet restore examples/ProjectionRules --source ./bin/feed
dotnet run --project examples/ProjectionRules --no-restore
```

```text
Original: A=2, B=0, C=4
Adjusted: A=5, C=7
Default input: 0 lines
```

### Copying and immutable collections

| Operation | Scope |
| --- | --- |
| `with` | Copy a verified struct and check expressions assigned to automatic `init` properties. Struct copies skip constructors. For a sealed record class, the immutability selection and storage rules above apply. The analyzer follows an explicit copy constructor and skips the original field initializers. A custom `init` remains unverified. |
| Creation and updates | Use supported scalars or verified models as elements. Supported overloads include `Empty`, `Create`, `CreateRange`, `Add`, `AddRange` and `SetItem` on immutable arrays and lists. With C# 12 or later you can spread a verified immutable collection, as in `ImmutableArray<int> next = [..items, 3];`. |
| Reads | `default(ImmutableArray<T>)` is uninitialized. Guard with `IsDefault` before enumerating or reading `Length` and with `IsDefaultOrEmpty` before reading the first item. For lists, exclude null and check `IsEmpty` before reading the first item. An unproved index can still produce PURE002. |
| Materialization | Chain `Where`, `Select`, integer `Skip` and `Take`, `Reverse()` or a simple `from … where … select` directly into `ToImmutableArray()` or `ToImmutableList()`. You can also pass a verified sequence to `CreateRange`. |

Replace `extra` inside the projection with `Environment.TickCount` to see PURE001 at the clock read. Remove the `lines.IsDefaultOrEmpty` branch to see PURE002 at `lines`. With this example's `default` input, the unguarded call throws a `NullReferenceException`. The package test checks the exception type and the `Orders.Adjust` frame.

Arbitrary `IEnumerable<T>` inputs, supplied arrays or spans, builders, indexed lambdas, custom comparers and escaping deferred results remain unverified. For PURE003, try enumerating external data at the caller and passing an immutable collection. Read a custom getter once into a local and check that same local before using it.

## Count deliveries by date

`DeliveryRules` counts two parcels per box on the requested day. Three and two boxes on February 29 give ten parcels. The four boxes on the next day do not contribute. An invalid index returns missing. The example uses Purity alone.

```sh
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

### Conditions checked

- `Apply` requires a checked caller to provide supported values and an inspectable callback. This works for a source-defined static generic helper that passes opaque values through and invokes a function argument directly. Each checked call verifies the concrete types and function. Replacing `2` with `Environment.TickCount` produces PURE001. Unchecked callers, storing or returning callbacks and general polymorphic dispatch have no such guarantee.
- Test both bounds of the same index against the same collection. Changing `>=` to `>` permits the first position past the end and produces PURE002. Guards include branching, early exits, integer switches, limited loops, stable locals and some conditions flowing directly from `Where` into `Select`. Termination is outside the contract.
- Use `FirstOrDefault`, `Aggregate`, numeric `Sum`, `Min` and `Max`. Possible integer sum overflow, an unseeded reduction or a minimum or maximum on a possibly empty sequence can cause PURE002. The example uses ordinary long addition. Check application limits explicitly when overflow must be ruled out.
- Use scalar `ImmutableDictionary` and `ImmutableHashSet` operations built with default comparers from `Empty` or supported `Create` calls. Comparers from arbitrary input dictionaries or sets remain unverified. A fresh local `StringBuilder` that stays inside a calculation can use selected Append and ToString calls.

## Check a price with an optional fee

`ShippingRules` uses the saved units even when a draft is edited.

```sh
dotnet restore examples/ShippingRules --source ./bin/feed
dotnet run --project examples/ShippingRules --no-restore
```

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

The first price includes 8 for shipping. The second uses the original three units with no shipping.

```text
608
600
```

- `Invoice.Total` uses direct reads of stored values in a sealed, non-generic source class. This also works for supported non-virtual methods and simple getters on a parameter. The analyzer checks the actual read, possible null access and the called body. The object may have other mutable fields. You cannot infer that the entire object can safely be returned or cached. Replacing `Units` with `DraftUnits` reads mutable state and produces PURE003.
- `Shipping.Pick<T>` runs on a verified value. Purity checks the receiver and each concrete type argument. It can also follow a generic helper returning a supported readonly struct with directly forwarded type arguments. In a static factory returning its own readonly struct, an open type parameter can be passed through, stored or null-checked. This cannot establish that every possible argument is immutable. Each checked caller must supply supported values. Unchecked callers and general virtual dispatch remain outside this guarantee.
- `Fees.Flat` depends on `Packing.Cost`. Purity checks the implicit static initialization of each referenced source type, including other parts of a partial type. It accepts a limited set of scalar expressions over readonly fields and stored get-only properties. Within a type, dependencies must precede the use in the same part. Explicit static constructors, cycles, unsupported calls and possibly throwing initializers remain unverified. Replace `7` with `Environment.TickCount` to see PURE003.

## Project values through a generic helper

`InvoiceRules` checks a filter and projection for a particular call.

```sh
dotnet restore examples/InvoiceRules --source ./bin/feed
dotnet run --project examples/InvoiceRules --no-restore
```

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

Both callbacks are obligations of the caller. The helper checks for a default array and materializes the result before returning it. Replacing `line.Price` with `Environment.TickCount` produces PURE001. Removing the default guard produces PURE002. Results of a successful call do not authorize another callback. A caller outside the checked scope can still supply an impure function.

A method such as `Project` is conditional on the actual types and functions supplied by checked callers. A helper can forward opaque values and pass its callback unchanged to another checked helper. Supported LINQ operators accept inline lambdas and exact static method groups from the same compilation. Instance method groups, arbitrary delegate storage and functions created outside this scope are not covered.

## Switch between recorded and live values

`ReplayRules` passes two functions to a generic helper. One returns a recorded value and the other reads the clock.

```sh
dotnet restore examples/ReplayRules --source ./bin/feed
dotnet run --project examples/ReplayRules --no-restore
```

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

With `true`, the helper cannot invoke `live`. Replacing `true` with `false` or `saved > 0` makes the clock reachable and produces PURE001.

Purity can omit the body of an inline lambda only when all uses are excluded. It still checks argument evaluation, the helper body and the actual type arguments. Replacing the `saved` argument with `Environment.TickCount` produces PURE001 even with `true`. If the condition or the uses cannot be established, all callbacks must pass inspection. These obligations apply to checked callers only.

## Framework values and external implementations

- Supported operations include signed and unsigned 8–64 bit integers, char, float, double, decimal, selected Math and MathF overloads, ordinal text searches, selected invariant numeric conversions and value operations on DateOnly, TimeOnly, DateTime, DateTimeOffset, TimeSpan and Guid. Nullable, value tuples and KeyValuePair require supported elements. Clock reads, randomness, ambient culture and local time-zone conversions have no blanket exemption.
- The types float and double support same-type `Equals` and parameterless `GetHashCode()`. This excludes calls through object, Nullable and interfaces. Hashes can collide and can vary across processes. For `new string(char, int)`, PURE002 flags potential exceptions unless the length is a compile-time constant from 0 through 0x3FFFFFDF.
- With a live Roslyn compilation reference, Purity can recheck public static methods and getter bodies on non-generic types. Callers can request a fresh body check even if the referenced C# project has no Purity markers. A producer with Purity selects the member with `[Pure]` on the member or type, or with `[assembly: PureByDefault]`. The check requires scalar by-value inputs and a scalar result or a synchronous void method. It follows up to three project edges within the original analysis budget. The caller must directly reference the same live compilation of each dependency. No external assumptions or suppressions carry over.
- Public static generic methods on non-generic types in a live project reference can also be checked in the producer for supported scalar type arguments, inputs and results. Unsupported constraints or dispatch remain unverified.
- For example, a display library can expose `public static string Pressed(bool active) => active ? "true" : "false";` under PureByDefault. A client can verify a call through a source reference. Changing the getter or method to read the clock reports PURE001 at the client call. A build with only DLL references can still report PURE003. Check the reference form used by the IDE and the command line. In a live project a previous PURE003 can become PURE001. Suppressing PURE003 alone will no longer hide a detected effect.
- The inspection covers the selected method and the calls it follows. Review assembly loading, module initializers and code that runs before entry separately. For example, a module initializer can write to a log even when the method itself only doubles a number.
- CheckBody can also inspect a limited set of static helpers on the same type and restricted static initialization. Offline results do not automatically change compiler diagnostics.
- Even a ProjectReference can yield only a DLL during a build. The optional [CheckBody tool](tools/CheckBody/README.md) inspects a trusted implementation DLL. For a method within its small IL subset, pass a reviewed SHA-256 and `--assume` to print a declaration for that exact signature and module ID. Review it before adding it to the consumer. You still get PURE005 on use. A stale module ID or reference assembly causes PURE004. Check the bytes you deploy separately.
- To pin a reviewed implementation DLL, run `dotnet run --file eng/ModuleId.cs -- path/to/Library.dll` and add `ModuleVersionId = "returned GUID"` to `AssumePure` or each `AssumePureWhen` alternative. Reference assemblies or mismatches cause PURE004. Trusted uses still produce PURE005. An ID supplies neither authentication nor a proof of purity. Check the implementation you deploy against the one you reviewed.

### Deciding how to use an external calculation

| Evidence in the consumer | Diagnosis and next step |
|---|---|
| Source body or a framework contract supported by Purity | Purity checks the call and its inputs. PURE002 indicates a possible exception. An effect has its own diagnostic. |
| Only a DLL reference with no supported contract | PURE003 remains. Consider running the external operation outside the checked calculation and passing in its result. |
| A valid assumption about a reviewed implementation | PURE005 identifies reliance on that assumption. Review the implementation again when upgrading. |
| A reference with a different module ID from the one pinned | PURE004 invalidates the declaration. Without other evidence the call returns to PURE003. |

For example, a caller can evaluate `SyntaxFacts.GetKeywordKind(name)` and pass a `bool isKeyword` into a calculation. Purity can check the calculation on that input. The lookup and the identity of the DLL loaded at runtime remain outside this guarantee. The [field study](tests/Field/README.md) retains all 17 original methods and also separates them by direct external calls. Assumptions and offline checks do not add automatic successes.

## Exceptions and stack traces

Allow for exceptional exits at every call. PURE002 highlights a visible cause. An intentional `throw new ArgumentOutOfRangeException(nameof(n))` can be appropriate even when the calculation depends only on its arguments. No diagnostic guarantees that execution will return normally.

The analyzer never wraps a method, catches or rethrows an exception, or caches a result. A caller can inspect the original exception and stack. Inlining and other runtime optimizations still affect which frames are visible. The package test disables inlining on the throwing method, constructor and getter and checks the exception type, parameter name and frame.

The analyzer recognizes direct construction of System.Exception, InvalidOperationException, ArgumentException, ArgumentNullException, ArgumentOutOfRangeException, OverflowException, NotSupportedException and DivideByZeroException with no arguments or string parameters. For the three-argument ArgumentOutOfRangeException constructor, the actual value must be an implicitly boxed scalar. The analyzer checks each argument expression for effects. Other exception constructors, handlers and rethrows remain unverified.

## Scope and verification

- Apply `Immutive.Purity.PureAttribute` to ordinary methods, instance constructors, properties, getters, lambdas, classes or structs. Other attributes with the same short name are ignored. The analyzer follows source helpers and supported getters in the current compilation even without the attribute.
- Supported results include bool, the numeric and framework values above, string, enums and verified models. The analyzer accepts by-value scalars and the inputs described above. Other generic models, cyclic models and unsupported field types remain unverified. The input check allows up to 256 model types, type arguments and fields combined. It includes local variables, branching and built-in arithmetic. Unchecked overflow can wrap without a diagnostic.
- Unsupported signatures, unrecognized external implementations, unsupported type initialization, recursive calls and exhausted analysis budgets produce PURE003. The limit per selected member or lambda is 4,096 visited operations and 128 levels of traversal. Each guard check follows by-value parameters with a budget of 256 traversal steps and 64 levels of logical nesting. An unproved condition can leave a diagnostic.
- A clean result depends on running the analyzer without suppressions. It does not establish business correctness, justify caching or allow evaluation order to change. Keep runtime validation and tests.
- Run `python3 -B eng/ci.py` from this directory to check diagnostics, the package contents and isolated consumers. The package targets Roslyn 4.14 or later. Use a fresh NuGet cache when rebuilding the same development version.

### Check how a calculation uses its inputs

A calculation can check whether a parcel is present even when the parcel is mutable. Neither method below produces a diagnostic.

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

- Change `IsMissing` to `parcel is null || parcel.Label is null`. Reading mutable state now produces PURE003. If the decision needs the label, pass the string read by the caller. Preserve the number of evaluations and the order of exceptions.
- Ordinary methods returning a basic scalar or void can ignore a by-value reference input, use direct null patterns, call `ArgumentNullException.ThrowIfNull` or test for a sealed class in the same compilation. Interface tests and custom equality operators are outside this rule. Actual argument expressions are checked at the call site. A body that never uses its instance requires no immutable receiver.
- `Label` reads a scalar through get-only automatic properties of sealed records in this compilation. A possible null along the path produces PURE002. This does not authorize constructing or returning the record or calling arbitrary getters. Reading storage on a closed generic sealed class requires `[Immutable]` or `[assembly: Model.ByDefault]` and checking all instance fields after type substitution. The projection check excludes types marked `[Model.Mutable]` or annotated with `StructLayout`. The extra checks have a budget of 4,096 steps across the search.
- When several callers in an IDE request diagnostics for the same referenced project, the analyzer can reuse declarations and semantic models within the exact same compilation. Each caller retains its own diagnostics, call path and cancellation. A DLL alone still cannot establish the implementation.

### Additional checks

- Start with a synchronous validator such as `[Pure] static void Require(int n, string name) { if (n < 0) throw new ArgumentOutOfRangeException(name, n, null); }`. PURE002 flags the throw. Substituting `Environment.TickCount` for the actual value triggers PURE001. A caller can reuse the same guard without suppressing diagnostics. The runtime still receives the original parameter name, actual value and stack trace.
- Ordinary void methods still require supported inputs, a verified receiver for instance methods, and a checked body. A static, non-generic `void Required(object? value, string name)` can test `value is null`. Reading members of that object remains unverified. This rule does not extend to void lambdas or external assumptions.
- The analyzer checks arguments to `ArgumentException.ThrowIfNullOrEmpty`, `ThrowIfNullOrWhiteSpace` and selected `ArgumentOutOfRangeException` guards on int and long, including `ThrowIfNegative` and `ThrowIfLessThan`. It retains PURE002. A direct `typeof(T) == typeof(int)` or `!=` comparison is supported. Arbitrary reflection remains unverified.
- When PURE003 identifies a parameter such as `entries`, try passing the scalar count or a verified snapshot needed by the calculation. Keep enumeration, custom comparers and writes outside that calculation. A signature diagnostic can also identify a receiver, result, generic constraint or dispatch issue. Recheck the body after resolving the first finding.

- In a constructor, `(Id, Price, Quantity) = (id, price, quantity)` can initialize the object's own readonly fields or get-only automatic properties. The analyzer checks the values on the right. It requires a verified model, a flat tuple of two to seven matching elements and direct storage. Custom setters, conversions and user-defined deconstruction remain outside this rule.
- A numeric expression such as `value.ToString("0.##", CultureInfo.InvariantCulture)` has a fixed culture. Unverified format strings can still produce PURE002. Omitting the provider can introduce a culture dependency.
- UTF-8 byte counts and a byte loop over `GetBytes(text)` are supported for a restricted static class with one readonly field initialized directly by the framework UTF8Encoding constructor with literal flags. Other static initializers, derived encoders and mutable clones are unverified. Invalid input can still throw.
- Checking a helper from several files can reuse up to 128 Roslyn semantic models and 1,024 statement reachability results within a compilation. Edited compilations get fresh state. Each entry still has its own analysis budget, call path and assumptions audit.

## Upgrade notes

### From 1.1.0-alpha.2 to 1.1.0-alpha.3

Restore the preview package and review new PURE001 warnings. An identifier's `GetHashCode()` can change across processes, even for ordinal comparisons. Keep the identifier itself for persistence. When a decision depends on the host OS, make it at the boundary and pass the choice into the calculation.

```csharp
using Immutive.Purity;

static class Names
{
    [Pure] public static int Key(string id) => id.GetHashCode(); // PURE001
    [Pure] public static string File(string id, bool appendExtension) =>
        appendExtension ? id + ".txt" : id;
}
```

`OperatingSystem.IsLinux()` can be constant in a particular runtime image. It still depends on the target platform. Caller-selected comparison rules can invoke user code through the current culture. Neither an apparently simple implementation nor a read-only signature establishes thread safety. The scalar overloads of `Ascii.IsValid(byte)`, `byte.Sign(byte)` and `BinaryPrimitives.ReverseEndianness(int)` now have explicit contracts. Overloads writing to a span need separate analysis.

### From 1.1.0-alpha.1 to 1.1.0-alpha.2

A call such as `"i".ToUpper()` depends on the current culture. The same input yields `I` in English and `İ` in Turkish. For identifiers use ordinal comparison. For text requiring linguistic rules choose the intended culture. `StringComparison.InvariantCultureIgnoreCase` applies fixed linguistic rules, while `OrdinalIgnoreCase` compares without linguistic sorting. Invariant rules can still vary between runtime or globalization data versions. Passing `null` to `"i".ToUpper(null)` also selects the current culture. The similar call `char.ToUpper('i', null)` throws instead. A user interface may legitimately need current culture. Keep that decision at the boundary and pass the result into the calculation.

The catalog recognizes more conversions, bit reinterpretations, math functions, string searches and casing with `CultureInfo.InvariantCulture`. `Convert.ToInt64(uint)` is safe, while `Convert.ToInt32(long)` can overflow (PURE002). The default representation of a nonnegative integer constant needs no sign. Negative constants can use the current negative sign (PURE001). An unknown signed value may still yield PURE003. Review new warnings for ambient state such as `GC.GetAllocatedBytesForCurrentThread()` before treating warnings as errors. Existing attributes and severities are unchanged.

### Reproduce the framework inventory

From `products/Purity` with SDKs 10.0.405 and 11.0.101 installed in one location, run `python3 -B eng/framework_inventory.py --out bin/framework --check` with a new output folder. Open `10.0.16.tsv` or `11.0.1.tsv` and search the declaration ID. Namespace totals and `changes.tsv` help locate gaps and API changes. Consumer builds scan neither complete packs nor implementation DLLs.

- `Category` and `Rule` describe the shared catalog. `Basis` records the source or primary review step for every declaration. Examples include a constant, storage, a virtual target, a callback or a body to inspect. `Shape` lists additional constraints. An `out` parameter indicates a possible write.
- `Scope` limits the description to the call, field read, getter or accessors. `Read` is the primary input and `Write` the potential visible write target. A getter contract never covers the setter. Check argument evaluation separately.
- `Determinism` distinguishes fixed-runtime behavior, process or platform dependencies, variability, conditions and unknowns. Fixed runtime assumes the same platform and globalization data. Process-dependent hashes with a comparison mode can also vary with the current culture. `Exception` records modeled risks, not all possible failures. `Condition` identifies what to check at the call site. `Unknown` does not rule out effects.

To inspect trusted local runtime images, add `--runtime` and use a fresh directory. The tool reads metadata and IL without running the inspected code. `*-runtime.tsv` identifies each method by runtime, target, assembly, SHA-256 and token. `*-review.tsv` matches possible bodies by declaration ID and suggests the next check. An ID match does not establish which assembly will load. `Getter` excludes setters. For `Accessors`, inspect the individual tokens before attributing a write. `NoMatch`, `Abstract` and `NoIL` leave the implementation unresolved.

For example, `List<T>.Add` contains an instance write. Whether it escapes the calculation depends on the target. `IntegerLeafIL` identifies a narrow straight-line integer pattern that loads an input. The scan does not determine reachability, effects of callees, JIT substitutions or thread safety. Its results never grant a contract automatically.

| Microsoft.NETCore.App.Ref | Assemblies | Members | Pure | Impure | Conditional | Unknown |
|---|---:|---:|---:|---:|---:|---:|
| 10.0.16 | 167 | 52,442 | 695 | 436 | 197 | 51,114 |
| 11.0.1 | 176 | 56,427 | 695 | 436 | 199 | 55,097 |

Each public declaration on a public type counts once per assembly, including constructors, operators, fields and events. Accessors count with the property or event. Implicit members, types themselves, inherited copies and packages outside these packs are excluded. Pure includes calls that may throw. Conditional rules inspect the receiver, arguments or exception conditions. Unknown means no catalog entry. Other analyses such as LINQ, calendar values and local builders can still recognize those calls. Counts describe the dictionary, not the success rate on application code.

### From 1.0.0 to 1.1.0-alpha.1

Restore the new package and review new PURE001 warnings before enabling errors in CI. A call to `TimeProvider.System.GetUtcNow()` now reports PURE001 even in a method with an unverified input. Pass the time into the calculation. A caller-supplied `TimeProvider` can return a fixed time and remains unverified. The same distinction applies to timestamps and local time. Reads of file metadata, random path names and process settings such as `Environment.ProcessorCount` can also trigger PURE001.

`Math.Sign(int)`, `BitOperations.PopCount(uint)`, ASCII character tests and `(text ?? "").PadLeft(4, '0')` can now pass without an assumption. `Math.Sign(double)` can throw on NaN and reports PURE002. A variable padding width can be negative. For string replacement, use a nonempty literal search string and ordinal comparison. `StartsWith(string)`, `int.Parse(string)` and `double.ToString()` use the current culture and can produce PURE001. Use `StringComparison.Ordinal` or `CultureInfo.InvariantCulture` if appropriate. An unknown comparison mode can still produce PURE003. The analyzer checks the resolved overload and its arguments. An effect inside an argument still produces PURE001.

### From rc.3 through rc.5

Since rc.4, PURE001 can include additional locations. Omitted conditional calls and more unreachable branches are excluded. Version 1.0.0 preserves the analyzer rules, five attributes and six diagnostic IDs of rc.5. Update the package version in the consumer and restore before rebuilding.

### Upgrading from rc.1

Purity can recognize an ordinary method whose only statement returns a literal `null` for an explicitly nullable class or interface, even if the unused by-value inputs or receiver are opaque. It still checks type initialization and argument evaluation. Some switch expressions that only test sealed types and have a fallback are also supported. Each arm and guard still requires inspection.

Conditional callback analysis tracks constants passed to unchanged Boolean parameters and follows one forwarding step. Beyond 32 arguments or a 1,024-step condition search, Purity falls back to inspecting all callbacks.

### Upgrading from beta.9

The package retains the same five generated attributes and six diagnostic IDs. Some calls now reach the body of a user-defined function even when its name matches a framework API. A PURE003 may become a PURE001 for a hidden effect or a PURE002 for an exception. In a project suppressing only PURE003 the new diagnostic can appear during a build. Review these calls before changing suppressions. With PureByDefault, a detected effect is an error.

Purity can follow a stored value through a small static helper that takes a sealed record. On some sealed generic types it checks which members the method reads. It also recognizes the string overload of `Equals` on `StringComparer.Ordinal` and `StringComparer.OrdinalIgnoreCase`. For static initialization it can check certain immutable `Empty` values and constructors that only store their arguments. Storing `EqualityComparer<T>.Default` does not establish that invoking it is pure.

## Compatibility and quality checks for v1

Version 1.0.0 establishes the compatibility baseline for attribute names, arguments and targets, along with the IDs and default severities of PURE001 through PURE006. Diagnostic wording and analysis precision can change. Use IDs for automation. Tests cover Roslyn workspaces and an automated Linux VS Code session with the Microsoft C# extension, including unsaved edits, undo and the overflow fix. Other IDEs have yet to be tested.

The [field census](tests/Field/README.md) records overlapping declaration requirements behind a single PURE003. For tool authors, the optional global Roslyn setting `immutive_purity_include_blockers = true` enables an additional declaration pass and puts details in `Diagnostic.Properties["Immutive.Purity.Blockers"]` where available. This is off by default. It keeps the original message, severity and location.

On Linux, use a full checkout, build the package as above and install `dotnet-coverage` 18.12.0. Run `python3 -B eng/quality.py --package bin/feed/Immutive.Purity.1.1.0-alpha.3.nupkg --out bin/quality` to create a fresh report directory. Open `index.html` for selected calculations and build times. The effect verification count includes PURE002. Check each target separately after measurement completes.

Add `--baseline /path/to/Immutive.Purity.1.0.0-rc.4.nupkg` with a trusted local build to run six balanced rounds with no Purity, rc.4 and the candidate. The comparison uses 8 and 128 callers and a copy of the LegacyOrders project. All three LegacyOrders builds use Immutability. Both versions use the same ModelContracts.ByDefault marker. Also supply `--companion /path/to/Immutive.Immutability.Analyzers.dll` from a trusted Immutability 1.1.0 build. Check `legacy.immutability_sha256` in both performance reports. Both versions keep the default diagnostic severities. The report separates the first build after restore from the six rebuilds and records elapsed time, CPU time and peak RSS. The Roslyn measurements separate the first diagnostic request from later edits and include managed allocation for each phase. The [field study](tests/Field/README.md) counts the original 17 separately from new samples and from reviewed external assumptions.

The quality report includes `census.json` for ordinary methods across four products. With a baseline, it compares the same inputs and writes `baseline-census.json`. Read primary reasons separately from overlapping signature features. These counts include methods that deliberately perform I/O or mutate state.
