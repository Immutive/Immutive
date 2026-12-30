[日本語](README.ja.md)

# Inspect which fields a C# aggregate reads after code generation

This [#480 experiment](https://github.com/Immutive/Immutive/issues/480) generated dependency diagrams for [order quantities](orders.md), [shelf numbers](shelf.md), [billing](billing.md) and [billing with Optimize disabled](disabled.md) from ordinary C#. It requires no separate model. The probe is outside the product NuGet.

## Results

- Changing the read in `lines.Sum(x => (long)x.Units)` and its verification expression to Shelf changed the targets of Total and the local verification function Show from Line.Units to Line.Shelf. Each graph has 14 unique edges. Quantities went from 200000 to 200003 to 200003. Shelf totals went from 100000 to 100000 to 100001. This shows which edits affect the projected result.
- The [five-product billing fixture](https://github.com/Immutive/Immutive/blob/6d98b4a309152fba403521a267b95095e998c54f7ba072f78c1358c64c744fe5/docs/experiments/optimize-billing/README.md) yielded 44 edges. They include Immutable on Reading, Pure on Amount, Range(0,9999) on MeterValue.Units and the generated TryCreate, the StructuralView BeginEdit and input Set, and SetItem and Sum on ValueList. Total reads Reading.Units. Its caller Run reads Bill.Price. With Optimize off, only the two interception edges for SetItem and Sum disappeared, leaving 42.
- A generator cannot rely on methods added by a peer in the same pass. The [analyzer](Probe/Probe.cs) observes the compilation after generation, including the resolved symbols, calls, reads and interceptors. It looks at references from user code and skips generated bodies. The compiler writes informational IMO480 diagnostics to SARIF. A [separate renderer](render.py) converts them to Mermaid. The probe adds no cost to ordinary product builds.

## Reading the graph and limits

Edges point from consumers to their dependencies. A read denotes a potential field or property read in source. A call points to a method defined in source. A use denotes collection or LINQ operations. An edit points to an editing API. An attribute marks a declaration. An intercept points to a compiler-recognized interceptor. Repeated edges collapse. Some punctuation uses fullwidth characters.

These are static relationships. A rule on MeterValue alone cannot prove every Reading passed validation. The probe cannot rule out spoofed attributes or account for dynamic dispatch, aliases, complete control flow, every write, snapshot lineage or execution counts. Lambdas are grouped with their enclosing declaration. Local functions with matching names can be ambiguous. Even an intercepted method can fall back at runtime. This report never authorizes optimization during that build.

## Reproduce

Use .NET SDK 10.0.405 and Python 3.10+. From this branch's root, prepare the [#478 fixture](https://github.com/Immutive/Immutive/tree/6d98b4a309152fba403521a267b95095e998c54f7ba072f78c1358c64c744fe5) in another worktree. We used Linux x64 and a local package from [#476](https://github.com/Immutive/Immutive/commit/fdaf59dde527e1edfa5fb2488c9f544e168bd67d37f11a3216338be8c8791f5b). Use a fresh NUGET_PACKAGES for different builds of the same package version.

```sh
git worktree add --detach ../billing-478 6d98b4a309152fba403521a267b95095e998c54f7ba072f78c1358c64c744fe5
billing="$(realpath ../billing-478/docs/experiments/optimize-billing)"
cd docs/experiments/optimize-evidence-graph
python3 -B run.py /path/to/Immutive.Optimize.0.2.0-beta.1.nupkg "$billing"
```

The [test](run.py) copies each application to a temporary directory, supplies its references and build settings and regenerates the diagrams. Three configurations also execute their own checks. The disabled fixture contains assertions requiring interception counts, so it only compiles. Expect `PASS 14 14 44 42`. The test checks specific expressions and type names. The analyzer and graph generator are independent of those names and source hashes.
