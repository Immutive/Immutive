# Maintain the API reference

[日本語](README.ja.md) · [Publisher](../api.py) · [Build and correct releases](../operations.md)

Build from the repository root with the SDK selected by `global.json`. The site build creates a temporary consumer project, resolves the selected references with MSBuild and reads the assemblies with Roslyn. This works for the desktop packages on Linux without executing Windows controls. A development build uses project references. A release build resolves exact NuGet versions, including package XML, and fails if a selected reference is missing.

1. Document the contract in the package XML comment. The publisher includes public types, nested types and declared public members. Property and event accessors stay with the member. Delegates include their call signature. Compiler-generated record helpers are omitted. Generated model methods and diagnostics have their own section in `api.py`.
2. Add missing messages to [translations.tsv](translations.tsv). Each row holds the original XML text with whitespace normalized, then a tab and its translation. The source column can be English or Japanese. Shared phrases are translated once. [supplement.tsv](supplement.tsv) gives the member XML ID without its prefix, English and Japanese where no summary exists, such as positional record properties.
3. For a documentation-only correction in a published version, leave the original lookup key in place and use an optional third column in the translation table for corrected source text. Apply the [correction procedure](../operations.md). For new development, edit the original XML comment and refresh the translation.
4. Run the tests and site build, then follow a search result through a signature link, switch languages and check the scope and example manually. An inventory check cannot judge the quality of the translation or whether a use case explains the API.

```sh
python -m unittest discover -s website/reference -v
python website/build.py --output artifacts/website
python website/check.py --site artifacts/website
```

Use a method-family link such as `../api/structureschema-1/#member-compare` from a guide. The type path encodes generic arity. Individual overloads have an additional stable suffix derived from the XML ID. Avoid linking by display order.

## Connect intent, use and declarations

Write one row in [guidance.tsv](guidance.tsv) per decision a reader needs to make. Each tab-separated row holds a stable group ID, a guide target such as `comparison/#select`, a feature title in English and Japanese, a reason to choose it in both languages, a concrete operation and its result in both languages, then the symbol families. Reuse a group when the decision and example apply to every listed member. Keep the exact overload contract, parameter meanings and enum value semantics in the localized XML descriptions. Give separate decisions separate rows, even on the same type.

- Use the Roslyn type ID without the common prefix `T:Immutive.StructuralView.`. Follow it with a colon and comma-separated member names. A plus sign covers the type itself. A constructor uses the type name. Separate different types with spaces. For Invariants, remove only `T:Immutive.` and use names such as `Invariants.Violation`.
- For example, ``StructureSchema`1:Select,IsSelected StructureSelection`1:+`` ties two members and the type of a selection to one explanation. `From*2` requires exactly two overloads. Adding a member or overload requires a review even if it reuses an XML comment or already has an example.
- Check the report at `api/coverage/` and [the declaration check](../coverage_report.py) for the packages being built. After reviewing a signature change, update only the affected package digest in [surface.json](surface.json). An approved digest alone establishes neither purpose nor a working example.
- Follow a result from search directly to an overload, then check its decision, example and guide in both languages. Confirm the example's preconditions and failure behavior against the linked code. API descriptions, consumer references and observed execution remain separate checks.

## How to interpret references to source code

[The extractor](Program.cs) reads the public declarations in the selected assemblies. An inherited member belongs to its declaring type. We keep explicit overrides, positional record properties and public APIs intended for generated code. The generated model itself varies by application, so its entry points appear in the generator guide. Each omitted metadata member has an XML ID and a reason.

| Reason | Where the information belongs |
|---|---|
| `accessor` | The property or event owns its get, set, init, add and remove operations. |
| `delegate` | The delegate signature describes invocation. Its runtime-provided methods and constructor do not require separate calls. |
| `implicit` | C# supplies a default value constructor for a struct or enum without a matching declaration. A default value need not be valid application data. |
| `record` | The compiler supplies equality, hashing, string conversion, copying or deconstruction. The check requires the compiler marker as well as a matching helper. |

[The site check](../symbols.py) builds the selected projects in isolation for .NET 10. It reuses [Roslyn overload resolution](../../eng/PlaygroundApi/Inventory.cs) and [the trace compiler inputs](../../eng/PlaygroundApi/TraceAnalysis.cs). During a single scan of the completed build, Roslyn reuses metadata for the same absolute reference path. Each project still gets its own compilation and diagnostics. Each reference matches both the assembly and the XML ID. A missing source declaration fails the build. Links point to the product revision. The site prioritizes the examples under `website/` and the Blazor client. The cache in `artifacts/website-bindings/` is local to the checkout and depends on project inputs, SDK, version and package set.

- **Sample references** include statically resolved calls, attributes, type uses, callbacks, Razor parameters and the implementation of `IDisposable.Dispose` for a synchronous `using var`. Comments, ordinary `nameof` expressions and unmapped generator output provide no usage evidence.
- **Executed sample lines** combine these bindings with Coverlet hits in the same project, file and line for a call, property, event or constant and its declaring type. The check runs the website console sample, workflows, scenario checks and Blazor render harness when their packages are present. It omits standalone type mentions, attribute declarations, Razor parameter names and implicit disposal from the executed count. A line hit cannot establish which branch on the same line ran, whether every argument combination works or whether readers understand the API.
- **Related tests** show static references in dedicated tests under `tests/` and `site/Playground.Tests/`. A link does not establish that a particular assertion ran. The Native AOT smoke build, dynamically compiled code, Windows interaction and browser behavior have separate checks. A missing link can mean indirect use, for example a framework invoking a component lifecycle method.
