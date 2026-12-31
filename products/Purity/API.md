# Immutive.Purity attributes and diagnostics

[日本語](API.ja.md) · [Run the first check](README.md) · [Examples and limits](Guide.md)

## Select what to check

Add `using Immutive.Purity;` to use these five attributes. The generator creates `internal` types in each compilation. An attribute with the same short name in another namespace does not enable the checks.

| Attribute | Where to use it | Effect |
|---|---|---|
| `[Pure]` | Ordinary methods, lambdas, instance constructors, properties, getters, classes and structs | Check a calculation and the calls Purity can follow. A marker alone does not establish that a callee is pure. |
| `[Impure]` | Members such as methods, instance constructors, properties and getters, or a class or struct | Allow I/O or other effects here. Calls from checked calculations to this boundary produce PURE001. |
| `[assembly: PureByDefault]` | Assembly | Check ordinary methods, instance constructors including primary constructors, and implemented getters by default. |
| `[assembly: AssumePure(...)]` | Consumer assembly | Trust one reviewed overload of an external static method. |
| `[assembly: AssumePureWhen(...)]` | Consumer assembly | Trust only calls for which Purity can establish the specified values of one or two arguments. |

- Member annotations take precedence over the declaring type, then the assembly default. A getter annotation takes precedence over its property. Combining `[Pure]` and `[Impure]` on the same declaration produces PURE006.
- Type selection covers all partial declarations. It does not extend to derived or nested types. To check an automatic getter independently, select it explicitly. The analyzer also examines storage at the read site.
- Top-level statements, static constructors, setters, local functions, lambdas and generated code are outside the default set of independent checks. Purity may still follow called code. Mark an explicit `Main` that performs I/O with `[Impure]`.

## Read and fix diagnostics

| ID | Default | PureByDefault | Meaning and action |
|---|---|---|---|
| PURE001 | Warning | Error | The calculation crosses an `[Impure]` boundary or encounters an effect such as mutable static state, a clock, console output or a write to caller storage. Pass a snapshot as input and move writes to the caller. |
| PURE002 | Info | Info | An explicit throw, arithmetic operation or null dereference may interrupt the calculation. For two int inputs, use `checked((long)p * q)` to widen before multiplication. Widening the result in `checked((long)(p * q))` is too late. |
| PURE003 | Warning | Error | The analyzer cannot establish purity. Inspect the indicated signature, call or operation. External calls such as `HashCode.Combine(x)` remain unverified. |
| PURE004 | Warning | Error | An assumption is invalid. Check the exact parameter list, condition name, value type and duplicate declarations. |
| PURE005 | Info | Info | This call relies on a consumer assumption. Follow the related locations to the declarations and check the implementation. |
| PURE006 | Error | Error | Both `[Pure]` and `[Impure]` apply to the same declaration. Keep just one. |

You can change severity per rule in `.editorconfig`. The [gradual adoption settings](README.md#choose-what-should-stop-a-build) leave possible exceptions and unverified code as suggestions. To stop the build on both as well, use the following settings instead.

```ini
[*.cs]
dotnet_diagnostic.PURE001.severity = error
dotnet_diagnostic.PURE002.severity = error
dotnet_diagnostic.PURE003.severity = error
dotnet_diagnostic.PURE004.severity = error
```

Add `dotnet_diagnostic.PURE005.severity = error` to block reliance on user assumptions too. Informational diagnostics may be hidden in console output.

### When there is more than one finding

Each selected member or lambda has one primary diagnostic in priority order PURE001, PURE003, PURE002. PURE004 also checks unused declarations. PURE005 reports each use of a trust declaration reached during inspection separately.

For PURE001, Roslyn’s `Diagnostic.AdditionalLocations` can include up to 16 more distinct effect locations. If your console shows only the first location, run `dotnet build --no-incremental -p:ErrorLog=purity.sarif%2Cversion=2.1` in the project directory and inspect `relatedLocations` in `purity.sarif`. Rebuild after a repair to check for remaining findings.

### How to handle exceptions

Leave PURE002 informational when the calculation allows exceptions. Purity does not catch or rethrow exceptions at runtime. The caller can inspect the original exception and stack trace.

In a Roslyn host that supports code fixes, preview widening the operands of a checked int product, sum or difference before an explicit long conversion such as `checked((long)(p * q))`. Skip this fix when the original overflow exception is intentional. Review one change at a time.

For signed division, excluding zero alone leaves the `MinValue / -1` case. For division and remainder, the analyzer recognizes a positive divisor when the same int or long parameter is tested in `q > 0 && p / q <= limit`, `q > 0 ? p / q : 0` or an early return such as `if (q <= 0) return false;` immediately before the final return. Choose the fallback that fits your rule. For rules allowing negative divisors, the analyzer also recognizes separate exclusions such as `q != 0 && q != -1`. More complex guards may still produce PURE002.

### How built-in rules apply

A framework rule applies to a resolved member. The analyzer checks arguments and receivers even when a method is pure. For `string.Equals(a, b, mode)`, the two current-culture modes can produce PURE001. Ordinal and invariant modes have no implicit current culture. A mode that cannot be established can produce PURE003. Picking a fixed comparison can change the meaning of a comparison. Choose the appropriate semantics first.

Review PURE001 before enabling errors. A process-dependent string hash can vary across runs even with `StringComparison.Ordinal`. An OS check such as `OperatingSystem.IsLinux()` can stay constant within one deployment. Neither guarantees the same output in another environment. Keep those choices at the boundary. PURE002 reports exception risk separately. A clean result does not imply thread safety or that a return value can be shared.

## Limit trust in external implementations

In the [external DLL example](Guide.md#trust-specific-calls-into-another-dll), compare `App/Program.cs` with `Vendor/Rules.cs`. A normal build may expose only a DLL, leaving calls that Purity cannot verify with PURE003. Consider obtaining the value outside the calculation and passing it as an argument first.

`AssumePure` and `AssumePureWhen` share the same constructor parameters.

| Parameter | Value |
|---|---|
| `Type declaringType` | Public non-generic type declaring the external method |
| `string methodName` | Name of a public static ordinary non-generic method |
| `params Type[] parameterTypes` | Every parameter type in declaration order. Omit only for a parameterless method. |

Arguments and results must be by-value scalars. Supported types are `bool`, signed and unsigned 8–64 bit integers, `char`, `float`, `double`, `decimal`, `string` and enums. These declarations cannot override inspection of your own source, core library contracts or explicit `[Impure]` boundaries.

| Named arguments | Applies to | Value |
|---|---|---|
| `string WhenParameter` and `object Is` | Required for AssumePureWhen | Exact parameter name and a non-null constant of the same type |
| `string AndParameter` and `object AndIs` | Optional for AssumePureWhen | A different parameter and a constant that must match at the same time. Set both together. |
| `string ModuleVersionId` | Optional for both | Module ID of the reviewed implementation DLL as a GUID string |

**Condition values** may be `bool`, `byte`, `sbyte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `char`, `string` or an enum. For a `byte` parameter use `Is = (byte)1`. The literal in `Is = 1` is an `int` and will not match. Conditions do not accept `float`, `double` or `decimal`.

To trust only a price and rate of `(100, 8)`, replace the unconditional declaration for `Pricing.Tax` in `examples/ExternalRules/App/Program.cs`, after `using Immutive.Purity;` and `using Vendor;`.

```csharp
[assembly: AssumePureWhen(typeof(Pricing), nameof(Pricing.Tax), typeof(int), typeof(int),
    WhenParameter = "price", Is = 100, AndParameter = "rate", AndIs = 8)]
```

Repeat the attribute with the same parameter names to add alternatives. Adding `(200, 10)` does not allow `(100, 10)`. Duplicate conditions, different parameter sets or mixing conditional and unconditional declarations invalidate the entire group for that overload.

**You are responsible for reviewing external bodies and initialization.** Purity still checks argument evaluation. Exceptions still propagate. A module ID is not a signature. Compare the referenced DLL with the one you deploy and review the assumption again when you update the dependency.
