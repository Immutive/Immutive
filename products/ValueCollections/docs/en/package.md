# Package and agent usage

[日本語](../ja/package.md) · [README](../../README.md)

## Runtime package

The package ID, assembly name, and root namespace are `Immutive.ValueCollections`. It contains `netstandard2.0` and `net10.0` assets, runtime XML documentation, the VC001, VC002 and VC003 analyzer, English/Japanese documentation, and the agent skill. See [supported environments](compatibility.md) for the runtime and compiler matrix.

Download the `.nupkg` from [GitHub Release 1.1.2](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.1.2) and verify its SHA-256 against `release.json` from the same release. See the [installation example](../../README.md#quick-start) and [quality report for 1.1.2](https://immutive.github.io/Immutive/reports/#Immutive.ValueCollections-1.1.2).

Versions 1.0.1 and 1.0.2 are unlisted and deprecated on NuGet.org. See the [release process](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md).

The source and package use Apache-2.0. The archive includes `LICENSE` and `NOTICE`.

## Try the development source

Run `dotnet run --project examples/QuickStart` from `products/ValueCollections` in the monorepo to see list equality and dictionary snapshots in action.

## Debug library source code

The runtime assemblies for both target frameworks and the analyzer assembly contain embedded Portable PDBs, with Source Link pointing to the exact Git commit used to build them. No separate symbol package is required.

In Visual Studio, open Tools > Options > Debugging > General, disable Just My Code and enable Source Link support. Step into a library call (F11), or check the Modules window for symbol status. See [Source Link debugging](https://learn.microsoft.com/en-us/visualstudio/debugger/how-to-improve-diagnostics-debugging-with-sourcelink).

The corresponding GitHub commit must be accessible. Release optimizations can affect stepping and the availability of local variables. Embedding debug symbols does not disable optimization.

## Analyzer

VC001, VC002 and VC003 are errors by default. VC001 was a warning in version 1.0.0; upgrading may require correcting built-in reference comparisons. Use `ReferenceEquals` for intentional identity comparisons. The analyzer detects built-in reference equality on statically identifiable value collections; it does not analyze dynamic runtime values.

VC002 is an error for discarded immutable update calls on library collection types and library-owned update extensions (including direct conditional calls). Retain the returned snapshot (`values = values.Add(item)`), or use an explicit discard (`_ = values.Add(item)`) when intentional. Builder mutations, calls via standard immutable interface types, ref/out methods and external methods/extensions are not analyzed by this rule.

The development analyzer also reports VC002 on each element that calls an immutable `Add` through a C# collection initializer. Release 1.1.2 misses this case. For example, `var values = new ValueList<int>(new[] { 1 }) { 2 };` keeps only `1`. The initializer discards the snapshot returned by `Add(2)`, so the error points to `2`. The same applies to `new Model { Items = { 2 } }` when `Items` is an `IValueList<int>`.

Pass both items to the constructor, as in `var values = new ValueList<int>(new[] { 1, 2 });`. In C# 12 or later, `ValueList<int> values = [1, 2];` also keeps both items. To edit an existing snapshot, use `values = values.SetItem(0, 3);` to keep the result `[3, 2]`. A mutable builder also works with initializers, for example `var values = new ValueListBuilder<int> { 1, 2 }.Build();`.

VC003 detects directly discarded results of library snapshot creation and conversion (`Build`, `ToValue*`, `SelectToValueArray`, collection factory methods) and `ToBuilder`. This includes `ToValueLookup`, `ToValueMultiSet`, both builders’ `Build()` calls and the `ValueMultiSet` factories. Keep the result or explicitly discard it when intentional. Direct constructor expressions, `MoveToImmutable`, `UnsafeMoveFrom`, ref/out methods and external methods are not diagnosed by VC003. The analyzer does not prove exclusive ownership or deep immutability. Standard .editorconfig diagnostic settings remain available (for example, `dotnet_diagnostic.VC001.severity = warning` for migration); explicit correct usage is preferred.

Since 1.1.0, VC002 and VC003 also detect discarded results at the end of a conditional access chain. Given a nullable array `ValueLookup<int, int>?[]? groups` with at least one element when present, `groups?[0]?.RemoveKey(1);` leaves the original lookup unchanged. Keep the result with `var updated = groups?[0]?.RemoveKey(1);` or explicitly discard it with `_ = groups?[0]?.RemoveKey(1);`.

## Bundled skill

Read `skills/immutive-valuecollections/SKILL.md` inside the restored package, along with its adjacent references. Select the copy belonging to the project's resolved package version.

Agents with package discovery can inspect `obj/project.assets.json` and the NuGet global-packages directory. The optional `dotnet-inspect` tool can list skills in a project; `dotnet-package-skills install` can copy package skills into `.agents/skills`. Configure discovery for the agent in use and update installed copies when changing the package version. Restore does not automatically register skills with every agent.

The package has no build target that silently copies instructions into the consuming repository.

Format and delivery references:

- [Agent Skills specification](https://agentskills.io/specification): “YAML frontmatter followed by Markdown content.”
- [Microsoft: Delivering Skills in NuGet packages](https://devblogs.microsoft.com/dotnet/delivering-skills-in-nuget-packages/): “updated skills can be co-located with updated binaries.”

## Validation

The harness verifies the actual archive's identity, runtime XML, analyzer placement, and bundled skill bytes. It builds and runs an isolated consumer with that archive, and builds deliberately incorrect reference-comparison, discarded-update and discarded-creation samples that must fail with their expected VC001, VC002 or VC003 error without severity overrides or warnings-as-errors. Passing compilation alone is not treated as proof that an analyzer loaded.
