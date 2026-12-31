# Replaying checkout sources

Run from `products/Purity` in a checkout with the .NET 11 SDK and reference pack.

```sh
dotnet run --project tests/Field -c Release
dotnet run --project tests/Field -c Release -- --package /path/to/Immutive.Purity.1.1.0-alpha.1.nupkg
```

The second form executes the specified package's analyzer and generator. Only use a trusted local build. Compare versions with the same SDK, runtime and checkout. The runner is opt-in because it reads sibling projects and repository samples.

## How the sample is chosen

The product census takes every ordinary authored method with a body in the four listed library projects, including linked files. Starting with local C# files outside bin and obj, it applies the explicit Compile Include and Remove paths in project order. This leaves the standalone Invariants comparison tool outside the library. The runner rejects conditions and globs on these entries. It does not evaluate imported MSBuild targets. Constructors, operators, getters, local functions, interface implementations with a distinct Roslyn method kind and generated declarations are outside this count. It compiles the sources in memory with C# 14, the SDK's Roslyn, .NET 11 runtime references, the projects' shared implicit usings and .NET 10 conditional branches. It runs the JSON generator required by StructuralView. This exercise does not reproduce every target framework or invoke other products' analyzers.

A separate business sample takes all static `bool` methods from the three applications' `Model.cs` files. It places the original declarations in a static class without model attributes so they run independently of the surrounding application. The original inputs and bodies remain intact.

The focused subset (`eligible`) selects synchronous static methods on non-generic types without method type parameters. Each parameter and return value must be a by-value primitive number, enum, boolean, character, string or DateTime. Selection uses Roslyn signatures before running Purity. All eligible results appear individually, including unsupported calls and methods that may throw. Groups with no eligible methods remain visible.

## Comparing code with and without direct third-party calls

For these 17 methods only, the runner inspects explicit Roslyn invocation operations before requesting Purity diagnostics. Each `Scope` line records the project and Roslyn declaration ID, then `local` if all such calls target this compilation or the assembly defining `System.Object`. Otherwise it lists the other assemblies and target declaration IDs. The final token is the observed primary result. This grouping does not track indirect dependencies, operators, property access or runtime dispatch. Framework calls can still cause effects, exceptions or unknowns.

[The fixed list](cohorts.txt) has 16 methods in the first group, including those with no calls, and one in the second. That one calls Roslyn's `SyntaxFacts.GetKeywordKind(string)`. The quality command rejects a change in membership or those direct external calls, even if the count is still 17. Review such changes against both versions before updating the list. The standalone runner still supports replaying older inputs.

- The 95% target uses all 17. The breakdown is descriptive. It cannot turn a miss into a pass.
- `quality.json` records `field.cohorts.local` and `field.cohorts.external`. Their counts must reconcile with `field`. The baseline uses the same list. The report separates clean results from exception risks.
- `field.trust` records the separate Roslyn experiment. `offline` describes only the implementation image. `valid_pin` records reliance on an assumption (PURE005). `stale_pin` records invalidation (PURE004) and the unverified call (PURE003). A null result means the corresponding experiment did not run. None changes the automatic result.

Run `python3 -B -m unittest discover -s tests/Field` from the product root for the report checks.

## Interpreting results

- `clean` counts methods without a primary diagnosis under PureByDefault. `effect`, `risk` and `unknown` count PURE001, PURE002 and PURE003 respectively. An exception warning does not imply an effect.
- For each of the 17 eligible methods, four independent revisions introduce an effect before the existing body. They read `Environment.TickCount`, call `Guid.NewGuid()`, read a mutable static field or call a helper reading that field. PURE001 must be an error at the exact injected span. The indirect probe checks the caller's edge. Compilation errors, unexpected diagnostics, a changed sample count or missed probes fail the run.
- Keep all 17 in the denominator. The unconditional effect verification count is `clean + risk`. Report the sample separately from the full census. These small cohorts and the 68 inserted effects do not estimate general precision or recall.

## Replaying the 1,956 unverified methods in #409

Build the current runner once. Run it **from the same input checkout** for both packages. The working directory determines the sources, independently of where the runner lives. The following example uses the beta.3 merge for input. Choose fresh output file names. Each run still exercises the separate samples, project references and 68 controls before writing JSON.

```sh
dotnet build tests/Field -c Release
runner="$PWD/tests/Field/bin/Release/net11.0/Field.dll"
git worktree add --detach /path/to/inputs 1482646be0735063bb4ad3cc57b802f80978a01f8b0f97e700a4c0092908dbee
cd /path/to/inputs/products/Purity
dotnet "$runner" --census /path/to/baseline.json --package /path/to/Immutive.Purity.1.0.0-rc.4.nupkg
dotnet "$runner" --census /path/to/candidate.json --package /path/to/Immutive.Purity.1.1.0-alpha.1.nupkg
```

Check `SourceTextSha256` for each project and file first. The digest uses the parsed source text encoded as UTF-8. Match `Methods` by project, repository-relative file and one-based identifier line and column. A linked declaration contributes once in each project that compiles it. Each method contributes at most one primary finding. Purity prefers a detected effect to an unknown and an unknown to an exception risk. For equal priority it retains the first finding. A signature check can stop before the body, so another cause can appear after a fix.

The RC census requests declaration details using the global analyzer option `immutive_purity_include_blockers = true`. For each PURE003 on an ordinary method the analyzer uses a separate search to check its own initializer, dispatch, parameter, receiver and result obligations. This pass leaves the main diagnostic and the proof budget of the original search unchanged. `Blockers` is null if the package supplies no details, or an empty array if the extra pass found no declaration obstacle. For example, a method can fail only in a nested body.

`parameter:0` and `ref:1` use zero-based positions. A declaration with more than 32 parameters reports `truncated`. The code `limit` indicates a depleted analysis budget. These codes are collected for investigation, not a complete list of defects. `MultipleBlockers` counts rows with more than one code. `DeclarationBlockers` counts individual occurrences, including multiple parameters on one method. Do not add these counts to the number of unknown methods.

| beta.3 project | Methods | Signature or dispatch | Type initialization | Unsupported binary operation | External implementation | Total PURE003 |
|---|---:|---:|---:|---:|---:|---:|
| Invariants | 11 | 6 | 5 | 0 | 0 | 11 |
| StructuralView | 1,361 | 1,197 | 153 | 1 | 0 | 1,351 |
| ValueCollections | 576 | 277 | 299 | 0 | 0 | 576 |
| Immutability | 18 | 7 | 10 | 0 | 1 | 18 |
| Total | 1,966 | 1,487 | 467 | 1 | 1 | 1,956 |

`Reasons` groups the invariant PURE003 messages. The original message and diagnostic ID remain in every affected row. `SignatureDetails` summarizes the analyzer's explanation within the signature group, combining parameter names under their shared reason. Beta.3 only reports `unspecified` at this level.

`Features` independently describes the entry signature using Roslyn and the focused sample's scalar definition. Of these 1,487 methods, 1,398 have several features. `SignatureShapes` assigns each method to its first matching row below. A feature alone cannot establish why a method failed or whether changing it would suffice.

| Entry signature feature | All matches, overlapping | First match only |
|---|---:|---:|
| Virtual or abstract | 18 | 18 |
| Async | 0 | 0 |
| By-reference parameter or return | 84 | 80 |
| Generic method | 463 | 413 |
| Generic declaring type | 701 | 485 |
| Instance member | 1,064 | 350 |
| Non-scalar input | 1,172 | 129 |
| Void | 222 | 7 |
| Non-scalar, non-void result | 976 | 5 |
| Other | 0 | 0 |

### Manual checks and adoption choices

Seven methods in the signature group have only the void feature. Start with validation performed on ordinary values. Review the body and all callees before treating a guard as free of effects.

| Source in the input checkout | What to check |
|---|---|
| StructuralView, `StructureFieldContract.Validate` and `StructureDefinitionSnapshot.ValidateText` | Both use the framework's whitespace guard. The latter also checks UTF-16 through a source helper. Keep exception diagnostics and check that helper. |
| ValueCollections, `Guard.NotNegative` and `Guard.NotGreaterThan` | Each compares integers and can throw with the actual integer value. Keep the check separate from collection updates. `Guard.NotNull(object?, string)` has an additional input constraint. |
| StructuralView, `CatalogStructure.Text` and `RenderLabelSet.ValidateCount` | Inspect the exception factory and composite formatting separately. A void return gives no guarantee about either dependency. |
| ValueCollections, `ValueJsonExtensions.Require` | Check the external JSON exception constructor independently of the Boolean condition. |
| StructuralView, `TypedScalarSequence<T>.IsPureDefaultType` | The binary operations compare `typeof(T)` with built-in types. This differs from comparing arbitrary objects using an overloaded operator. |
| Invariants and StructuralView, linked `ResourceText.For` | The type initializes a shared table. The method itself queries and populates the cache. Keep the lookup outside the calculation and pass in the resolved string. |
| ValueCollections, `ValueStack<T>.GetHashCode` | The type initializes `Empty`. The method also calls a supplied comparer and stores a hash. A persistent stack does not by itself guarantee a pure hash calculation. |
| Immutability, `Finding.Identifier` | Roslyn's keyword lookup is external. Resolve the keyword flag at the boundary and pass it into the formatting step, or keep the dependency visible as described below. |

## Checking a reviewed external dependency

`Finding.Identifier` calls Roslyn's `SyntaxFacts.GetKeywordKind(string)`. The original consumer gets PURE003. A separate compilation adds an explicit `AssumePure` pinned to the reviewed SDK 11.0.101 implementation. It must give PURE005 on the lookup, related to the policy tree. A stale pin must give PURE004 and leave PURE003 on the call. The runner keeps the assumed case out of the verified count. The review is skipped on an unfamiliar SDK module or an analyzer without pinning support.

The reviewed Microsoft.CodeAnalysis.CSharp 5.12.0.0 module has ID `a5ad2489-3eb3-4320-a49e-7699aa8cc747`. Its keyword lookup references string length, character indexing and string equality. In a manual check, `class` returned ClassKeyword, while `CLASS`, `@class`, `partial`, empty and null returned None. These observations motivate the test assumption. They do not prove purity or authenticate the DLL. Review each new implementation independently.

### What can the implementation image establish?

`ExternalBody` runs a separate offline experiment on trusted compiler outputs. It reads the PE metadata and IL without invoking the target methods. It scans all branches of one static string-to-enum lookup, with a 4,096-byte IL budget. It recognizes only a small set of instructions and exact framework string operations. It assumes valid compiler IL and the expected framework libraries. It does not establish termination, exception safety or which image a consumer will load.

In the reviewed SDK both the lookup body and the type initializer pass their separate offline checks. The only operation before the private static readonly assignment is construction of a sealed, fieldless nested class. Its constructor does nothing except call the exact framework object constructor. This establishes no behavior of methods on the stored comparer. The type's `BeforeFieldInit` flag leaves the timing of initialization open. Only the Field experiment inspects the string-to-enum lookup. The CheckBody CLI shares the initializer check but does not accept enum returns. Normal analyzer builds still give PURE003 without an assumption.

The 21 separate controls compile same-signature replacements in memory. They include a stored comparer, a writable replacement, and two clock reads in the comparer's instance or static constructor. They exercise string operations, direct and conditional clock reads, mutable state, a helper, implicit and explicit type initialization, synchronization, module initialization, reference-only metadata, version changes, both sides of the budget limit and a return to the original body. No finding is cached by name or version. These controls add no methods to the product sample.

## Checking other applications

The following groups were chosen by source and declaration kind before running Purity. Each `Transfer` line has its own denominator. Automatic storage properties do not enter the count.

| Source under products/StructuralView | Selection | Manual assessment |
|---|---|---|
| examples/LegacyOrders/Order.cs | Whole file, both constructors, ShippingLabel, Replace and Total | The order stores the supplied depot and immutable array. ShippingLabel reads stored data. Replace constructs another order. Total can overflow decimal. The line constructor rejects nonpositive quantities and assigns three stored values. |
| site/Playground/App.razor.cs | Both static methods, copied into a standalone class with the System.Globalization import | Number uses a fixed decimal format and the invariant culture. Pressed selects one of two fixed strings. Neither reads UI state. |

For a separate project-reference check, expose those same two Playground methods as public static methods on a public class. Two client methods forward their input unchanged. `DisplaySource` uses the live C# compilation, including the producer's PureByDefault policy. `DisplayDll` references its emitted binary instead. Both bodies must be rechecked in the first case and remain unverified in the second. These two reference forms use the same inputs and are not independent additions to the 17 methods. Offline inspection of those exact bytes with [CheckBody](../../tools/CheckBody/README.md) places only Pressed within its small IL subset. Number takes a decimal. Neither observation changes the client diagnostics.

The original order classes lack an immutability declaration. `LegacyOrdersOptIn` recompiles the same source with `ModelContracts.ByDefault` in a separate tree using the sibling marker generator. Only beta.7 and later recognize this spelling. Compare beta.8 and rc.1 timings with the same Immutability 1.1.0 DLL and this opt-in using `eng/compare.py`. This checks Purity's own structural inspection and does not run the Immutability analyzer. Count the five methods only once within each configuration. A missing opt-in, unsupported API or unsupported constructor expression can yield PURE003 even for a calculation reviewed as free of effects.

## Comparing beta.4 and beta.5

Use the same checkout for both packages. Match each authored method before comparing its first diagnostic. A change from PURE003 to PURE001 exposes an effect and does not count toward verification. A change to PURE002 verifies absence of effects while retaining a possible exception. Keep source edits and marker experiments separate from the unmodified sample. See [input examples](https://github.com/Immutive/Immutive/issues/421) and [edit measurements](https://github.com/Immutive/Immutive/issues/424).

## Detect mistakes even in unverified methods

Run from the same checkout for both inputs. Use two trusted local nupkgs, the .NET 11 SDK, and a new directory for each run. Set `baseline` and `candidate` to absolute paths. A runner built from rc.5 can check either package. A different working directory under another Immutive checkout selects a different source population.

```sh
out=$(mktemp -d)
dotnet build tests/Field -c Release
runner="$PWD/tests/Field/bin/Release/net11.0/Field.dll"
dotnet "$runner" --prevention "$out/old.json" --census "$out/old-clean.json" --package "$baseline"
dotnet "$runner" --prevention "$out/new.json" --census "$out/new-clean.json" --package "$candidate"
python3 -B eng/prevention.py "$out/old-clean.json" "$out/new-clean.json" "$out/old.json" "$out/new.json"
python3 -B -m unittest discover -s tests/Field
```

The four production projects above are compiled in memory. Each of five variants inserts one operation at entry in **every** ordinary method body in that project, including methods with unsupported signatures. Expression-bodied methods are represented as equivalent statement bodies. The original projects are never changed and the inserted code never runs. Compiler errors, analyzer failures and missing methods invalidate the comparison.

The variants read a clock, create a GUID, assign to a shared static field, write to the console, or call a helper reading shared state. A hit requires PURE001 at error severity under PureByDefault and the exact inserted span in the corresponding method. A different finding does not count as a hit. The unknown cohort is fixed from the original **baseline** PURE003 declarations. Compare the per-kind counts as well as the 95% aggregate, and inspect regressions individually.

These are entry probes. They measure neither arbitrary late edits nor false positives. Other bodies in the same variant are also changed, so a caller finding outside the inserted expression cannot establish a hit. Assess false positives on separately classified inputs. Keep the historical 17 examples and their 68 controls as a distinct check. They do not determine readiness for the mistake-prevention use case.
