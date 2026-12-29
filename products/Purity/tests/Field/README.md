# Replaying checkout sources

Run from `products/Purity` in a checkout with the .NET 11 SDK and reference pack.

```sh
dotnet run --project tests/Field -c Release
dotnet run --project tests/Field -c Release -- --package /path/to/Immutive.Purity.1.0.0-beta.2.nupkg
```

The second form executes the specified package's analyzer and generator. Only use a trusted local build. Compare versions with the same SDK, runtime and checkout. The runner is opt-in because it reads sibling projects and repository samples.

## How the sample is chosen

The product census takes every ordinary authored method with a body in the four listed library projects, including linked files. Constructors, operators, getters, local functions, interface implementations with a distinct Roslyn method kind and generated declarations are outside this count. It compiles the sources in memory with C# 14, the SDK's Roslyn, .NET 11 runtime references, the projects' shared implicit usings and .NET 10 conditional branches. It runs the JSON generator required by StructuralView. This exercise does not reproduce every target framework or invoke other products' analyzers.

A separate business sample takes all static `bool` methods from the three applications' `Model.cs` files. It places the original declarations in a static class without model attributes so they run independently of the surrounding application. The original inputs and bodies remain intact.

The focused subset (`eligible`) selects synchronous static methods on non-generic types without method type parameters. Each parameter and return value must be a by-value primitive number, enum, boolean, character, string or DateTime. Selection uses Roslyn signatures before running Purity. All eligible results appear individually, including unsupported calls and methods that may throw. Groups with no eligible methods remain visible.

## Interpreting results

- `clean` counts methods without a primary diagnosis under PureByDefault. `effect`, `risk` and `unknown` count PURE001, PURE002 and PURE003 respectively. An exception warning does not imply an effect.
- For each of the 17 eligible methods, four independent revisions introduce an effect before the existing body. They read `Environment.TickCount`, call `Guid.NewGuid()`, read a mutable static field or call a helper reading that field. PURE001 must be an error at the exact injected span. The indirect probe checks the caller's edge. Compilation errors, unexpected diagnostics, a changed sample count or missed probes fail the run.
- Keep all 17 in the denominator. The unconditional effect verification count is `clean + risk`. Report the sample separately from the full census. These small cohorts and the 68 inserted effects do not estimate general precision or recall.

## Checking a reviewed external dependency

`Finding.Identifier` calls Roslyn's `SyntaxFacts.GetKeywordKind(string)`. The original consumer gets PURE003. A separate compilation adds an explicit `AssumePure` pinned to the reviewed SDK 11.0.101 implementation. It must give PURE005 on the lookup, related to the policy tree. A stale pin must give PURE004 and leave PURE003 on the call. The runner keeps the assumed case out of the verified count. The review is skipped on an unfamiliar SDK module or an analyzer without pinning support.

The reviewed Microsoft.CodeAnalysis.CSharp 5.12.0.0 module has ID `a5ad2489-3eb3-4320-a49e-7699aa8cc747`. Its keyword lookup references string length, character indexing and string equality. In a manual check, `class` returned ClassKeyword, while `CLASS`, `@class`, `partial`, empty and null returned None. These observations motivate the test assumption. They do not prove purity or authenticate the DLL. Review each new implementation independently.

### What can the implementation image establish?

`ExternalBody` runs a separate offline experiment on trusted compiler outputs. It reads the PE metadata and IL without invoking the target methods. It scans all branches of one static string-to-enum lookup, with a 4,096-byte IL budget. It recognizes only a small set of instructions and exact framework string operations. It assumes valid compiler IL and the expected framework libraries. It does not establish termination, exception safety or which image a consumer will load.

In the reviewed SDK the method body fits this subset. The declaring type also has a static initializer that constructs and stores a comparer. Its `BeforeFieldInit` flag leaves the timing of initialization open. The experiment stops at the initializer and makes no claim that a lookup runs it or that the initializer has observable effects. The consumer still gets PURE003.

The 17 separate controls compile same-signature replacements in memory. They exercise string operations, direct and conditional clock reads, mutable state, a helper, implicit and explicit type initialization, synchronization, module initialization, reference-only metadata, version changes, both sides of the budget limit and a return to the original body. No finding is cached by name or version. These controls add no methods to the product sample.

## Checking other applications

The following groups were chosen by source and declaration kind before running Purity. Each `Transfer` line has its own denominator. Automatic storage properties do not enter the count.

| Source under products/StructuralView | Selection | Manual assessment |
|---|---|---|
| examples/LegacyOrders/Order.cs | Whole file, both constructors, ShippingLabel, Replace and Total | The order stores the supplied depot and immutable array. ShippingLabel reads stored data. Replace constructs another order. Total can overflow decimal. The line constructor rejects nonpositive quantities and assigns three stored values. |
| site/Playground/App.razor.cs | Both static methods, copied into a standalone class with the System.Globalization import | Number uses a fixed decimal format and the invariant culture. Pressed selects one of two fixed strings. Neither reads UI state. |

For a separate project-reference check, expose those same two Playground methods as public static methods on a public class. Two client methods forward their input unchanged. `DisplaySource` uses the live C# compilation, including the producer's PureByDefault policy. `DisplayDll` references its emitted binary instead. Both bodies must be rechecked in the first case and remain unverified in the second. These two reference forms use the same inputs and are not independent additions to the 17 methods.

The original order classes lack an immutability declaration. `LegacyOrdersOptIn` recompiles the same source with `ImmutableByDefault` in a separate tree using the sibling marker generator. This checks Purity's own structural inspection and does not run the Immutability analyzer. Count the five methods only once within each configuration. A missing opt-in, unsupported API or unsupported constructor expression can yield PURE003 even for a calculation reviewed as free of effects.
