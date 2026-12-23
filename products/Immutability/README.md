# Immutive.Immutability

[日本語](README.ja.md)

This **preview** checks C# types marked with `[Immutable]` at build time for state that can change after construction. Diagnostic rules and supported hosts may change before the first stable version.

## Try it in a new project

Check [GitHub Releases](https://github.com/Immutive/Immutive/releases) for availability. Once published, save the attached `Immutive.Immutability.1.0.0-preview.1.nupkg` in `local-feed/` under an empty working directory. No GitHub Packages token is required. The analyzer and attribute generator run at build time without adding a runtime DLL.

Create these two files next to `local-feed/`. Use `net10.0` with SDK 10.0.405 or `net11.0` with SDK 11.0.101.

**Demo.csproj**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <LangVersion>14.0</LangVersion>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Immutive.Immutability" Version="1.0.0-preview.1" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

**Models.cs**

An array allows writes after construction. A read-only interface hides the implementation. The last example uses an immutable array of immutable elements.

```csharp
using System.Collections.Generic;
using System.Collections.Immutable;
using Immutive.Immutability;

[Immutable] sealed record OptedIn(int[] Items);           // IMM001
[Immutable] sealed record View(IReadOnlyList<int> Items); // IMM002
[Immutable] sealed record Snapshot(ImmutableArray<int> Items); // OK
```

```sh
dotnet restore Demo.csproj --source ./local-feed
dotnet build Demo.csproj --no-restore
```

| Type | Build result |
|---|---|
| `OptedIn` | **IMM001** The array can be modified. |
| `View` | **IMM002** The implementation’s immutability is unknown. |
| `Snapshot` | Neither warning is expected. |

Change the member types in `OptedIn` and `View` to `ImmutableArray<int>` and rebuild to clear both warnings. The analyzer checks elements too. An `ImmutableArray<byte>` passes, while an `ImmutableArray<byte[]>` triggers IMM001.

For an existing project, add the package reference and keep your current sources when adding the local folder. The sample’s `--source` restricts that restore to one directory.

## Diagnostic scope

- **IMM001** detects writable instance fields, including private caches and the backing fields of auto-properties with setters. It also detects field-like instance events, writable `ref` fields, arrays, List, Dictionary, HashSet, Queue and Stack.
- **IMM002** covers unverified external types, open type parameters, unsealed classes, classes with a base other than object, read-only references and traversal limits (depth 64 or 4,096 marked types). If the analyzer also finds mutable state, IMM001 takes precedence.
- The analyzer recognizes bool, char, sbyte, byte, short, ushort, int, uint, long, ulong, float, double, decimal, string, enums, Guid, DateOnly, TimeOnly, DateTime, DateTimeOffset and TimeSpan. It checks the elements of Nullable, ImmutableArray and ImmutableList and inspects instance fields of marked structs and sealed classes.
- Both diagnostics are warnings on the annotated type name. A clean build does not guarantee safe ownership, thread safety or acyclic objects. Static state, arbitrary getters and unsafe operations are outside the contract.

## Adoption

- The generator defines an internal `Immutive.Immutability.ImmutableAttribute` in each consuming assembly. Remove the prototype's global attribute, import the new namespace and check that `OptedIn` produces IMM001.
- The evaluation targets C# 14 command-line builds on Linux and Windows with SDK 10.0.405 (net10.0) and 11.0.101 (net11.0). Live IDE diagnostics, earlier hosts and compatibility with published releases are unverified.
