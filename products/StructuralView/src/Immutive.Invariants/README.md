# Immutive.Invariants

[日本語](README.ja.md)

Create models only when the data meets your rules.

For example, require a booking to end on or after its start date. A booking that starts on June 10 and ends on June 9 is rejected.

When booking creation succeeds, save or pass on the returned value. If you only need to check mutable settings on load, you can check the rules directly in an existing validator such as `IValidateOptions<T>`. A successful `TryCreate` constructs a new value. If you discard it and keep using the original settings, you must validate them again after changes.

The .NET 10 package includes a C# source generator and analyzer. It works without a StructuralView schema, UI or runtime package dependency.

## Install in the model project

Download `Immutive.Invariants.1.8.0.nupkg` from [GitHub Release 1.8.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.8.0). To build it yourself, run `dotnet pack src/Immutive.Invariants -c Release -o artifacts/packages` from `products/StructuralView`. Use the version you built in the steps below.

**New project without other packages, source mapping or central version management.** Put the file in `./packages` under the project and run `dotnet package add Immutive.Invariants --version 1.8.0 --source ./packages` there. This selects the folder for this command only. For a fresh restore, run `dotnet restore --source ./packages`.

**Existing project or multiple sources.** Keep your existing sources and mappings. A single `--source` overrides the configured sources for that restore and can prevent other packages from resolving.

1. Use a trusted folder containing only this package, here `./packages` next to the repository's `NuGet.Config`. Add `<add key="invariants" value="./packages" />` inside its `packageSources`. If this section contains `<clear />`, add the source after it. The directive removes earlier sources.
2. If Package Source Mapping is enabled, add `<packageSource key="invariants"><package pattern="Immutive.Invariants" /></packageSource>` inside `packageSourceMapping`. Here too, place the entry after any `<clear />` in this section. Use the same unique key in both places. Map only this ID and keep existing dependencies on their approved sources. With central management and multiple sources, missing mappings can cause `NU1507`. In that case, configure mappings too, including approved sources for existing direct and transitive dependencies. If another source explicitly maps the same ID, resolve which source to use first.
3. With central package management, add `<PackageVersion Include="Immutive.Invariants" Version="1.8.0" />` to an `ItemGroup` in the applicable `Directory.Packages.props` and `<PackageReference Include="Immutive.Invariants" />` to an `ItemGroup` in the model project's `.csproj` only. If a central entry already exists, use its version and the matching file. Without central management, add only `<PackageReference Include="Immutive.Invariants" Version="1.8.0" />` to the model project.
4. Run `dotnet restore` in the model project without `--source`. Keep the folder available for future restores, including on build agents. If `NU1100` mentions Package Source Mapping, check the listed package ID, source key and folder before changing the target framework. Correct the mapping and retry.

## Try the generated factory

[Quality reports](https://immutive.github.io/Immutive/Invariants/#quality)

Select the exact package version to check tested scenarios and build cost. The development page covers candidates only.

Keep the end at 20 minutes. Changing the start from 10 to 30 puts it after the end, which violates the rule.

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

Count each entry in the current result. For `Order`, `errors[0].Members` lists `Start` and `End` for one violation. `Window.TryCreate(-1, 61, out _, out var ranges)` reports two `RangeAttribute` violations, one for each property. Neither the code alone nor object identity identifies an occurrence.

Arguments follow property declaration order. Use named arguments when a mix-up would be costly. A failed `TryCreate` returns false, a null model and all applicable violations. Each violation has a code and property names. `Create` throws `InvariantException` with the same violations. To change one value, pass all values through the factory again. Rules must be pure, deterministic and safe for all inputs, including values outside individual ranges.

In the **1.1.0 build**, a factory without language resources can reuse an immutable `Violation` and a single-item list for each declaration. It checks the applicable rules on every call and caches no inputs or decisions. For two or three failures it returns a separate collection for that call without building an intermediate list. First use and multiple failures can still allocate. Models with language resources still create diagnostics on failure.

## Translate a violation

For the example above, use `[GenerateInvariantFactory(ResourceType = typeof(Text))]` on `Window`. Declare `internal sealed class Text;` in your project's root namespace. Add `Window_Order` to `Text.resx` and `Text.ja.resx` in the project root. Add the excerpt below at the end of `Main` to translate the same violations without running the rules again.

```csharp
foreach (var error in errors)
{
    Console.WriteLine(error.GetMessage(System.Globalization.CultureInfo.GetCultureInfo("en-US")));
    Console.WriteLine(error.GetMessage(System.Globalization.CultureInfo.GetCultureInfo("ja-JP")));
}
```

| Key | Text.resx | Text.ja.resx |
|---|---|---|
| `Window_Order` | End cannot be earlier than start. | 終了時刻を開始時刻以降にしてください。 |
| `Window_Start` | Start time | 開始時刻 |
| `Window_End` | End time | 終了時刻 |
| `Range` | {0} must be between {1} and {2}. | {0}は{1}～{2}の範囲で指定してください。 |
| `Window_Range` | {0} must be between {1} and {2} minutes. | {0}は{1}～{2}分で指定してください。 |
| `Window_Start_Range` | Choose a start time between {1} and {2} minutes. | 開始時刻は{1}～{2}分で指定してください。 |

Select the first nonblank entry in the neutral .resx in field, model, shared order. Translate that key in every language. ResourceManager searches parent cultures and the default resources for that key only.

`Required` follows the same order. Both templates take the field label `{0}`. `Range` also takes the lower and upper bounds `{1}` and `{2}`. A custom rule uses literal text from `Type_Member_Code` → `Type_Code` → `Code` for one member and `Type_Code` → `Code` for several. Missing messages and malformed templates fall back to the violation code. For `Create`, call `GetMessage` on each item in `InvariantException.Violations`.

StructuralView users can share these resources with Validation and Editing via `[StructureDisplayResource(typeof(Text))]` on the model. If you specify both attributes, use the same resource type. Define warnings in Validation.

## Find the nearest order quantity

**Available since 1.1.0.** Use the downloaded `Immutive.Invariants.1.8.0.nupkg` or build it as described above. In a fresh console project without central version management or source mapping, put the file in `./packages` and run `dotnet package add Immutive.Invariants --version 1.8.0 --source ./packages`. For existing projects, follow the installation steps above with version `1.8.0`. Replace the console project's `Program.cs` with the example below.

A customer wants 41 units. There are 40 in stock, each unit costs ¥395, the budget is ¥15,548 and packs contain three units. The sales screen can offer the closest valid quantity using the same rule that checks an order at submission.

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

The result is `Offer 39`. The search checks 41, 40, 42 and 39 in that order. Thirteen packs cost ¥15,405. Each match pairs the original `Input` with the accepted `Model`. Returning null rejects that input. With `maxMatches: 1`, the first match wins, so the order of inputs determines the preference.

| Settings for this example | CheckedCount | IsComplete | IsFeasible |
|---|---:|---|---|
| Four checks, one match | 4 | false | true |
| Three checks, one match | 3 | false | null |
| Only 40 through 42, three checks | 3 | true | false |

`Integers` includes both endpoints and defaults to ascending order. With `nearestTo`, it tries shorter distances first, choosing the smaller number on a tie. The target can lie outside the range. Reversed bounds throw `ArgumentOutOfRangeException` immediately.

`Scan` accepts any input sequence and a factory returning a reference type. Set `maxChecks` to zero or more and `maxMatches` to at least one (default `int.MaxValue`). Each checked input costs one factory call. At either limit, the scanner may advance the iterator once more to determine whether the sequence ended. It never calls the factory on that extra input. Use a side-effect-free sequence, avoid consuming a live queue and set a small match limit to bound retained results. A scan with no matches or a match limit of one avoids building an intermediate list. Cancellation via `cancellationToken` throws `OperationCanceledException`.

A complete scan covers only the supplied inputs. The application chooses which fields may change and the range to try. Ask the customer before changing the order and recheck stock and budget when saving.

## Check rules for one changed field

In Invariants 1.2.0, changing the start time can trigger just the start range and ordering checks. Enable `GenerateRules = true` on the model. Run this example in a fresh console project as `Program.cs`.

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

The start is in range but later than the end. Each entry in `Rules` represents one declaration. Required and range checks follow property order, then custom rules follow declaration order. Two entries can share a `Code` and argument-ordered `Members`. Check all matching entries. Do not persist their positions or infer edit permissions.

`Input` holds unchecked values. `IsSatisfied` returns true on success, false on failure and null when a missing required reference prevents a custom check. The required check itself returns false. Exceptions propagate. A subset cannot establish full validity. At submission, `Evaluate()` calls `TryCreate` once, including rules already checked individually. Keep its model and violations for later use. Evaluate again when inputs change.

Generation is off by default. Enabling it adds code and reserves `Input` and `Rules` as model and member names and `Evaluate` as a property name. Qualify external types with conflicting names.

## Check incomplete input

With Invariants 1.3.0, a queue with capacity 8 can wait for a count, reject 0, or use automatic allocation when the caller explicitly supplies null. Run this in a fresh console project.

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

Enable `GeneratePartial` independently of `GenerateRules`. Use an initializer or a `with` copy. Omission leaves an argument missing, even if no rule reads it. Assigning `default`, 0 or null supplies a value. A null required reference fails its own check and skips dependent predicates. A nullable integer passes the range check on null. Custom rules can still reject null.

`Evaluate()` returns `(Model, Violations, Missing)`. Until every property is supplied, it checks only rules with all arguments present, in factory order, and returns a null model even when there are no violations. Missing names follow property order. They do not indicate edit permission or what to ask next. With all arguments supplied it runs `TryCreate` once. Only a non-null model establishes success. Exceptions propagate. Partial evaluation adds generated code and reserves the model and member name `Partial` and the property name `Evaluate`.

Rebuilding with 1.3.0 adds `DeclaredRange` to range violations and to range entries in `Rules` when generated. These are inclusive integer bounds for that declaration. In this example 9 is in range but exceeds capacity. No input values are added to the diagnostic. Custom rules, even with code `RangeAttribute`, and older generated binaries provide no bounds. A null result gives no information about other constraints.

## Supported models

- **INV001** — Declare one top-level, non-generic, sealed partial class or non-positional record in a single declaration. Only the type is `partial`. Use public get-only auto-properties without initializers. The generator owns the private constructor. Inheritance, other constructors, mutable state, `init` and `set` are unsupported.
- **INV002** — Declare at least one uniquely named static bool rule or inclusive `Range(int, int)` on an `int` or `int?` property. Each argument matches a distinct property by position and type. Other validation attributes are rejected.
- **INV003** — Call the factory even inside the type.
- **INV004** (information, 1.1.0) — A direct integer comparison conflicts with the allowed values. For example, `[Range(1, 64)]` and `static bool Fits(int n) => n > 64;` can never pass together. Check the range, argument order and comparison at the reported expression. The generator checks a single expression-bodied comparison (`<`, `<=`, `>`, `>=`, `==`, `!=`) between non-nullable `int` inputs or integer constants. This includes folded literals and `int.MinValue` or `int.MaxValue`. Other named constants are skipped because another generator could change what the name refers to. INV004 checks one rule at a time. See INV005 below for combinations. Silence does not guarantee a valid input exists. To see the diagnostic in CLI builds, set `dotnet_diagnostic.INV004.severity = warning` under `[*.cs]` in `.editorconfig`. Runtime validation is unchanged.

Supported values are bool, char, signed and unsigned 8/16/32/64-bit integers, float, double, decimal, DateOnly, TimeOnly, DateTime, DateTimeOffset, TimeSpan, Guid, enums, their nullable forms, string and string?. The factory passes values directly to your rule, including null for optional inputs and unnamed enum values. Check allowed codes or flag combinations in the rule. Range accepts null on int?. A null for string produces `RequiredAttribute` and defers rules that need that input. The checks assume ordinary C# with analyzers enabled. They cannot prevent reflection, unsafe code or suppressed diagnostics.

You can also use another model with `[GenerateInvariantFactory]` in the same compilation as a child. To update a part of the model, pass the replacement child and any unchanged children to the parent factory together. The factory reuses the children and checks the parent rules. A missing required child produces `RequiredAttribute`. An optional child passes null to its rules. Collections, direct self-references and child models from other assemblies are unsupported. [Try the delivery plan example](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/website/invariants/Program.cs).

## Find conflicting rules

The queue needs at least 8 slots, but its capacity is capped at 7. Each rule can pass by itself. Invariants 1.4.0 reports **INV005** when their combination is impossible. Add this example to a project that references the package.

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

Set `dotnet_diagnostic.INV005.severity = warning` under `[*.cs]` in `.editorconfig` to see the diagnostic with `dotnet build`. By default it is informational. It identifies Required, Fits and Ceiling and the properties they compare. If capacity 8 is allowed, change Ceiling to `n <= 8` and rebuild. The diagnostic disappears and `QueueLimits.Create(8, 8)` succeeds. Check which business requirement should change before editing it.

The generator combines the first 128 eligible comparisons in declaration order and reports at most one conflict per model. It uses the same non-nullable int operands and constants as INV004 with `<`, `<=`, `==`, `>=` or `>`. Each rule must directly compare inputs or an input and a constant in its expression body. Individually impossible comparisons stay with INV004. Comparisons of an input to itself, `!=`, arithmetic on inputs, nullable inputs, compound conditions and block bodies do not participate in INV005. Other supported rules can still demonstrate a conflict. Silence does not guarantee that a solution exists. Runtime checks and construction are unchanged. No external solver is required.

## Analyze valid inputs and changes

Which orders between 36 and 45 units stop fitting when stock drops from 40 to 38? Use the same `OrderLine` from [the order example](#find-the-nearest-order-quantity). The optional `--analyze` command, introduced in 1.5.0, runs the real `TryCreate` for each input in scope.

**Use trusted builds and synthetic data.** The tool executes code with its own process privileges and prints inputs and violations. Use deterministic, side-effect-free rules. Avoid instrumented builds and production environments. A row limit cannot interrupt a single factory call.

1. Build the order example in a .NET 10 console project named `Orders` with `dotnet build -c Release`. Substitute the DLL name if your project has a different name.
2. Open the 1.8.0 nupkg as a ZIP and extract `tools/CompareInvariants.cs.txt` with its directory. Keep the model's dependencies beside the DLL.
3. Run this from the project directory using a compatible .NET SDK (10 or later). No application startup or model change is needed.

```sh
dotnet run --file tools/CompareInvariants.cs.txt -- --analyze bin/Release/net10.0/Orders.dll OrderLine Quantity=36..45 Stock=40 BudgetYen=15548 --change Stock=38
```

The first `Accepted Quantity: 36, 39` becomes `Accepted Quantity: 36`. The `Newly rejected` example shows that quantity 39 now fails `OrderLimit`. This comparison exits with 1 because it found a change. Remove the change option and narrow the scope to `Quantity=40..42` to see all three inputs rejected. That result applies only to the selected scope.

- Give `--analyze` a DLL and the fully qualified model name. All inputs must be non-nullable `int` values. Use case-sensitive `Name=N` to fix a value or `Name=MIN..MAX` for an inclusive interval. Explicit values can probe outside the declared range. Omitted inputs use the declared `Range`. Supply any missing bounds.
- `--change` replaces one fixed value and pairs rows with identical remaining inputs. To compare rule changes, use `--against OTHER.dll` instead. Input names, types and order must match. An omitted input uses the smallest interval covering both declared ranges. Comparison covers acceptance and the ordered violation codes and member names. Messages, range metadata and model contents are outside its scope.
- Read a successful example, counts and examples grouped by rejection pattern, and counts and examples for each kind of difference. When only one input varies, consecutive accepted values form intervals. The tool displays up to 12 intervals and 12 rejection patterns per side and flags omissions. Rules may share codes and members. Reported violations do not establish a minimal conflict or prescribe a fix.
- The last input varies fastest. The default cap is 4,096 rows. Set a different bound with `--limit 10000`. Representative examples are checked again. Fix known values first since the number of rows is the product of all interval sizes.
- On completion, a single run exits with 0 for at least one match or 1 for none. A comparison exits with 0 for no observed difference or 1 for a difference. Truncation, errors and unsupported inputs exit with 2. `Incomplete` covers only the visited prefix, even if a difference was seen. Check consent and current inventory in the application before committing a change.

## Find a witness or a minimal conflict

All 40 units are reserved. Can you take another order for 0 to 100 units? Invariants 1.6.0 can show why no quantity works and what changes if one unit becomes available.

In a .NET 10 console project named `Orders`, [install 1.8.0](#install-in-the-model-project) and add this `Allocation.cs` beside `Orders.csproj`. Keep `Program.cs` in place.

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

Extract `tools/CompareInvariants.cs.txt` from the 1.8.0 package into the project, preserving the `tools` directory. **Use only trusted, uninstrumented builds and synthetic data.** The tool runs the rules and the generated factory and prints inputs. Use deterministic rules without side effects. Run these commands from the project directory with .NET SDK 10 or later.

```sh
dotnet build Orders.csproj -c Release
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Allocation OnHand=40 Reserved=40 Quantity=0..100 --minimum
```

The tool exits with 1 and reports `Conflict: Range(Quantity), Fits`. Zero fits the stock limit but fails the minimum quantity. One meets the minimum but exceeds available stock. The `Without` lines show inputs that satisfy the remaining rules **in this conflict** when you omit one declaration. Other rules can still fail. `Fits` is the method name. Its violation code is `Stock`.

With 39 units reserved, ask for one valid order.

```sh
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Allocation OnHand=40 Reserved=39 Quantity=0..100
```

The tool confirms `Witness: OnHand=40, Reserved=39, Quantity=1` with `TryCreate` and exits with 0. Recheck current stock in the application before saving.

- Use case-sensitive `Name=N` or inclusive `Name=MIN..MAX`. The search keeps these bounds fixed. Omitted inputs span all signed 32-bit integers. Each declared `Range` counts as one rule that can be removed.
- By default, removing any one rule from the reported conflict makes the rest of that set feasible. Another conflict may have fewer rules. `--minimum` checks smaller sets and returns one with the fewest rules. This can take exponentially more work.
- The tool splits input ranges and can rule out entire regions at once. `--limit N` bounds the number of regions checked across the whole search (default 4,096), including conflict checks. If the search runs out of budget, encounters unsupported code or errors, or fails to reproduce a result, it exits with 2. Feasibility remains undetermined.
- Use an ordinary C# build with up to 64 non-nullable `int` inputs and 128 rules. The tool reads compiled instructions (up to 512 bytes per predicate). It supports loading arguments and constants, signed comparisons, equality and unchecked 32-bit addition and subtraction with wraparound. For branches, helper calls or checked arithmetic, try [`--finite`](#check-prices-and-approvals-on-an-order) or [`--analyze`](#analyze-valid-inputs-and-changes) over a small range.

## Check shipments from two warehouses with Z3

An order requires 1,000,000,001 units. The contract caps total shipments at one billion. With roughly 10¹⁸ possible allocations, the default search can run out of budget. In 1.7.0, you can use Z3 to identify the conflicting rules on the same build.

Add this `Split.cs` to the `Orders` project from the [previous example](#find-a-witness-or-a-minimal-conflict). `A` and `B` are the quantities shipped from each warehouse. `Demand` is the requested total.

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

The default search reaches its 4,096-region limit and exits with 2. In many regions each condition on the total still looks feasible in isolation.

**Only if you want to use Z3**, download and extract the appropriate ZIP from the [official Z3 4.15.4 release](https://github.com/Z3Prover/z3/releases/tag/z3-4.15.4). These examples assume extraction under your home directory. On Windows, keep the accompanying DLLs beside the executable.

| Test platform | ZIP | Shell variable (sh on Linux, PowerShell on Windows) |
| --- | --- | --- |
| Linux x64 | `z3-4.15.4-x64-glibc-2.39.zip` | `Z3="$HOME/z3-4.15.4-x64-glibc-2.39/bin/z3"` |
| Windows x64 | `z3-4.15.4-x64-win.zip` | `$Z3 = "$HOME/z3-4.15.4-x64-win/bin/z3.exe"` |

Z3 uses the [MIT license](https://github.com/Z3Prover/z3/blob/z3-4.15.4/LICENSE.txt) and is distributed separately. Other versions, macOS and Arm64 are unverified. The Invariants library, generator, normal builds and default search never download or launch Z3.

```sh
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Split A=0..1000000000 B=0..1000000000 Demand=1000000001 --minimum --z3 "$Z3"
```

The tool exits with 1 and reports `Conflict: Requested, Available`. The `Without Requested` example totals at most one billion. The `Without Available` example totals at least 1,000,000,001. Now reduce only the demand by one unit.

```sh
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Split A=0..1000000000 B=0..1000000000 Demand=1000000000 --minimum --z3 "$Z3"
```

The tool exits with 0 and prints one `Witness` totaling one billion. The allocation can vary.

- Only `--solve` accepts `--z3`. Specify the absolute path to a trusted executable. The tool sends supported integer expressions and input bounds to a local child process through standard input. Keep the rules in C#. The same instruction restrictions and minimality guarantees apply as in the default search.
- With `--z3`, `--limit` counts queries (default 4,096). Each query starts a process, including subset checks. The search shares one `--timeout-ms` budget (default 30,000 ms). Operating system operations and application code can take longer.
- The original rules and generated factory check witnesses. The tool trusts Z3 for unsatisfiability. A missing executable, `unknown`, invalid reply, process failure or exhausted budget gives exit code 2 with no conclusion. Check the executable and inputs, narrow the scope or omit both `--z3` and `--timeout-ms` to use the default search.

## Check prices and approvals on an order

For an invoice without approval, the total after rounding to two decimal places must be at most 500. Can you accept the same quantity if the unit price rises from 500.005 to 500.006?

In a .NET 10 console project named `Orders`, [install 1.8.0](#install-in-the-model-project) and extract `tools/CompareInvariants.cs.txt` from the package, keeping the directory. Keep `Program.cs` and add this `Quote.cs`. Your regular C# rules can use `if`, `switch`, short-circuit evaluation and `decimal.Round`.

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

**Use trusted builds and synthetic data.** The `--finite` search runs each rule on every specified combination of its arguments, even invalid quantities, and prints examples. Use side-effect-free, deterministic rules that terminate on these inputs.

```sh
dotnet build Orders.csproj -c Release
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Quote --finite OrderId=4000000001 UnitPrice=500.005..500.008 Quantity=0..1 Approved=false Method=Invoice --minimum
```

The four unit prices are 0.001 apart. Rounding to even gives 500.00 for `500.005`. The tool finds a `Witness` with quantity 1 (exit 0). Raise just the lower bound.

```sh
dotnet run --file tools/CompareInvariants.cs.txt -- --solve bin/Release/net10.0/Orders.dll Quote --finite OrderId=4000000001 UnitPrice=500.006..500.008 Quantity=0..1 Approved=false Method=Invoice --minimum
```

The result is `Conflict: Range(Quantity), Credit` (exit 1). Quantity zero meets the credit rule but fails the minimum. One exceeds the credit limit. With `Approved=true`, one is feasible again. The default conflict becomes feasible when you remove any one of its rules. Use `--minimum` for one conflict with the fewest rules in this scope.

### Scope and limits

- Results apply **only to the specified combinations**. Supply all inputs (up to 64, non-nullable). Inclusive `int` and `long` ranges advance by one. For `decimal`, use the same number of fractional digits at both ends. The last digit sets the increment. Use a minus sign for negatives only, no redundant leading zeros, exponent, negative zero or values that would require rounding.
- Single values and comma lists also work. Examples include `UnitPrice=1.0,1.00` (scale preserved), `Approved=false,true` and `Method=Card,Invoice`. Use the exact declared enum names. Duplicates, including two aliases for one enum value, are invalid.
- Use up to 128 rules. `Rule rows` sums the number of argument combinations for each rule. `--limit N` caps that sum and separately the regions visited throughout the search (default 65,536 each, with a hard cap of one million rows and one million values per input). The first example takes 2 quantity rows, 1 order ID row and 8 credit rows, 11 in all. A single rule spanning many fields, such as a total across many order lines, can exceed the budget.
- To [use Z3](#check-shipments-from-two-warehouses-with-z3), append `--z3 "$Z3"`. The local solver combines indices into the evaluated tables. The limit counts queries in place of regions. The row cap still applies. The tool rechecks witnesses against the rules and generated factory and trusts Z3 for unsatisfiability.
- An exception, exhausted budget or unsupported input leaves the result open (exit 2). Correct exceptions, narrow the inputs or adjust the budget after checking the row count. For simple comparisons across broad integer ranges, consider [the default search](#find-a-witness-or-a-minimal-conflict).

## Compare two versions of a rule

Changing `start <= end` to `start < end` rejects a window that starts and ends at 0. You can find this example and save a regression test without writing a second specification.

Use `tools/CompareInvariants.cs` from the 1.1.0 source tree. In the 1.1.0 package use `tools/CompareInvariants.cs.txt` in the same command to keep the source out of project builds. Release 1.0.0 does not contain the tool. Build both versions of your application into separate directories, including their dependencies. From this directory, run the following with .NET SDK 10 or later, substituting your paths and the full model name. **Use trusted builds only.** This executes both factories in the current process. Their assembly loading contexts are separate, with no security isolation.

```sh
dotnet run --file tools/CompareInvariants.cs -- before/App.dll after/App.dll Window --test before/WindowRegression.cs
```

If you see `The two application DLLs have identical bytes`, check whether you built the changed source and selected the right output directories. Rebuild the changed application and rerun the command if needed. The tool still runs both factories because their dependencies can differ. A missing notice does not establish that the rules changed.

Look for `Newly rejected: Window(Start = 0, End = 0)` and the new `Order` violation. The tool also reports newly accepted inputs and changes to ordered codes and members when both versions reject. It skips localized text and the contents of successful instances.

The report shows the first example in each category. If another sample in that category differs from the example in violation codes, members or their order in either version, a note appears below the example. Review those differences too. The note alone does not tell you how many rules changed.

For each observed category, `--test` saves one example of the **previous** behavior in a new file. Move it into a test project that can access the model and call `InvariantRegression.Run();` from your test. Rename the generated class if its name conflicts with another type. Run against each version and review intentional changes before keeping the expectations. Existing files are never overwritten. Omit `--test` for a report only.

Use a top-level, non-generic model with the same input names, order and types in both versions. Inputs can be `int`, `bool`, `int?` or `bool?`. The tool samples boundaries, neighbors, nulls where applicable and some integer constants from compiled rules. It can miss values such as a threshold computed in another method. **No observed change does not establish equivalence.** Keep important domain cases and runtime checks.

The default limit is 4,096 inputs per comparison. Adjust it with `--limit N`. Exit 1 indicates observed differences, even when sampling stopped early. Exit 0 means the selected samples completed without a difference. Exit 2 indicates an error, unsupported input or a limit reached without a witness. Normal builds never run this tool.

### Reuse inputs from existing tests

A test may already pass a computed order quantity or time slot to a factory without checking every violation. You can replay those exact calls on both versions. No change to the C# tests or models is required.

Build a separate copy of the tests with the 1.1.0 generator and `tools/CaptureInvariants.rsp`. Run your usual tests against that copy with `IMMUTIVE_INPUTS` set to a fresh, private, absolute directory. For example, from a project with an existing test command, use these steps in a POSIX shell. Point `tools` at the 1.1.0 package's tools directory and replace the project, assembly and model names.

```sh
work=$(mktemp -d) &&
dotnet test Tests.csproj --artifacts-path "$work/build" -p:CompilerResponseFile="$PWD/tools/CaptureInvariants.rsp" --environment "IMMUTIVE_INPUTS=$work/inputs" &&
dotnet run --file tools/CompareInvariants.cs.txt -- before/App.dll after/App.dll Window --inputs "$work/inputs" --explore --test "$work/WindowRegression.cs"
```

For a console test driver, use `dotnet build` with the same artifacts path and response file, then set `IMMUTIVE_INPUTS` only when running the built driver. Use ordinary builds for the two DLLs being compared. Keep capture builds out of distribution. If your build already uses a compiler response file, preserve its settings when adding the capture symbol.

**Use synthetic test data only.** Capture records supported factory inputs, including rejected calls, across the instrumented projects. A search can expose many candidate inputs even if it displays only one match. Numbers and printed examples can contain sensitive data. Keep the directory and output private and discard them after review. Only a capture build with the variable set writes files. Each model per loaded assembly records up to 4,096 distinct tuples. Check that the tests finished successfully and use a new directory each time.

- `--inputs DIR` first tries recorded values for the old assembly name, model and ordered parameter signature. It then tries the usual samples. Missing or incompatible records for the requested model are errors. A recorded result is never used as an expected outcome.
- `--explore` also varies integers by one, scans inclusive ranges of at most 128 values and tries equal pairs with matching bounds. It keeps other values from the tests where possible. You can use it alone with default inputs. This can expose a rule such as `start == end && start + end == 34` even if no test passed 17.
- Each example identifies its source. All stages share `--limit` after deduplication, so a large test set can leave less room for exploration. Reaching either the capture or comparison limit without a difference returns 2. If coverage matters, also run the ordinary comparison separately. Sampling can still miss changes.
