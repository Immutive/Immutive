# Supported environments

[日本語](../ja/compatibility.md) · [Package usage](package.md) · [API contracts](api.md)

## Package assets and checks

The package contains `netstandard2.0` and `net10.0` runtime assemblies. NuGet selects the nearest compatible asset for the consuming project.

| Consumer | Selected asset | CI check |
| --- | --- | --- |
| .NET 10 | `net10.0` | Contract tests, coverage, and an isolated package consumer |
| .NET Framework 4.8 target (`net48`) | `netstandard2.0` | Shared contracts and an isolated consumer executed on the Windows runner's installed Framework 4.8 or newer |
| .NET Framework 4.7.2 | `netstandard2.0` | Consumer compilation against 4.7.2 reference assemblies |

The Framework checks consume the same NuGet archive produced by the modern validation job. The report records the application target and the installed runtime's [registry Release value](https://learn.microsoft.com/en-us/dotnet/framework/install/how-to-determine-which-versions-are-installed) separately. Running a net48 application on Framework 4.8.1 does not test the original 4.8 runtime; the same distinction applies to 4.7.2. Earlier Framework versions and other .NET Standard-compatible runtimes are not part of this execution matrix.

The `netstandard2.0` asset depends on `System.Collections.Immutable`, `System.Memory`, and `Microsoft.Bcl.HashCode`. NuGet also resolves their transitive dependencies. Use PackageReference and normal restore rather than copying only the ValueCollections DLL. Framework executables may need automatic assembly binding redirects; the package consumer checks exercise them.

A separate [CI experiment](https://github.com/Immutive/ValueCollections/actions/runs/49899754851) published and executed isolated consumers of the released `1.0.0` package with both trimming and Native AOT on Linux x64 (Ubuntu 26.04, .NET SDK 10.0.405). QuickStart and Recipes, including the fictional analysis workflow, passed without suppressing linker warnings. [Additional checks](https://github.com/Immutive/ValueCollections/actions/runs/49900849869) also passed for Deque, MultiMap and PriorityQueue updates. Development builds also exercise the actual candidate package with trimming and Native AOT on Linux x64 and Windows x64 in [regular CI](https://github.com/Immutive/ValueCollections/actions/runs/49916506999), including representative operations across all storage families. Both RIDs passed for candidate `1.0.1-dev.1`. These checks verify the tested workloads and RIDs only; other RIDs, all APIs, and a general AOT compatibility claim remain unverified.

## Floating-point NaN values on Framework

Framework's standard default floating-point comparers can give different hashes to equal NaN payloads. Use the explicit `FloatingPointComparers.Double`, `Single`, `NullableDouble`, or `NullableSingle` policy when constructing collections containing such data. Apply the same policy to external BCL HashSet/Dictionary instances before transferring their ownership. Existing tables with an inconsistent comparer require reconstruction; ownership transfer retains their stored buckets. See [floating-point comparison](api.md#floating-point-comparison) for the contract and example. A comparer for an object, tuple, or application type must account for its own floating-point fields.

## Compiler and analyzer

Application code can use constructors, arrays, and the immutable interfaces with C# 7.3. Collection expressions such as `IValueList<int> values = [1, 2, 3]` require a compiler with C# 12 support. Nullable analysis requires a compiler with C# 8 support. These conveniences do not change the collection's runtime contract.

The bundled analyzer (VC001, VC002 and VC003) targets Roslyn 4.8 APIs. Its minimum tested compiler host is the .NET SDK 8.0.100; Microsoft's corresponding Visual Studio version is Visual Studio 2022 17.8. The runtime library itself does not require that SDK to be installed on the user's machine. Older analyzer hosts are outside the supported development environment.

## API across targets

- `IValueList`, `IValueSet`, `IValueDictionary`, `IValueOrderedDictionary`, `IValueStack`, and `IValueQueue` inherit the corresponding standard immutable interfaces on both targets.
- Interfaces contain contracts, without default interface implementations. External implementations must supply the value-interface members and inherited standard members, including comparison policies and bulk operations.
- The .NET 10 asset additionally implements the standard `IReadOnlySet<T>` interface on value sets and set builders. That standard type is unavailable in the .NET Standard 2.0 contract. Use `IValueSet<T>` or `IImmutableSet<T>` for portable code.
- Ordered dictionaries expose their own struct enumerator. Their public signatures do not depend on the generic BCL `OrderedDictionary` introduced in .NET 9.
- Frozen storage remains available through the official immutable collections dependency. Its speed can differ between runtimes; the [complexity specification](complexity.md) defines the algorithmic contract.

For older C# source syntax, construct a collection as follows:

```csharp
IValueList<int> values = new ValueList<int>(new[] { 1, 2, 3 });
System.Collections.Immutable.IImmutableList<int> standard = values;
standard = standard.Add(4);
```

## Developing this library

Library development uses the SDK in `global.json` and nullable analysis. Newer C# syntax that lowers to the supported runtime contracts is permitted; features requiring a newer runtime, such as default interface implementation, must not enter the portable asset.

Microsoft documents language/TFM pairings separately: using a newer language version than the one associated with a target TFM is unsupported by that policy. This library's use of newer syntax for its portable build is validated by its own compilation and runtime checks; it is not a claim that Microsoft supports every such language/TFM combination. See [C# language versioning](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/language-versioning).

When using C# 14 with an older target and `System.Memory`, call `Enumerable.Reverse(array)` explicitly for a non-mutating LINQ reversal. `array.Reverse()` can bind to the in-place span operation, which returns `void`. See Microsoft's [documented overload-resolution change](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/breaking-changes/compiler%20breaking%20changes%20-%20dotnet%2010#enumerablereverse).

Reference: [Roslyn host versions](https://learn.microsoft.com/en-us/visualstudio/extensibility/roslyn-version-support), [.NET Standard compatibility](https://learn.microsoft.com/en-us/dotnet/standard/net-standard), and [Microsoft runtime support lifecycle](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core).
