# Immutive.Interning

[日本語](README.ja.md)

Share repeated records and their children within a chosen scope while preserving differences such as decimal scale.

## Import a batch

Suppose a quote must keep the exact amount as entered. Two different product codes can still share a price. Define these types in the [model project](sample/Models/Models.csproj).

```csharp
using Immutive.Interning;

namespace Catalog;

[Internable]
public sealed partial record Price(string Currency, decimal Amount);

[Internable]
public sealed partial record Quote(string Code, Price Price);
```

An [application](sample/Program.cs) referencing the compiled model can now share fully constructed values. Keep the returned reference.

```csharp
using Catalog;
using Immutive.Interning;

var batch = InterningContext.CreateStrong();
var a = batch.Intern(new Quote("A", new Price("USD", 1.00m)));
var b = batch.Intern(new Quote("B", new Price("USD", 1.00m)));
var c = batch.Intern(a with { Price = new Price("USD", 1.0m) });
Console.WriteLine(ReferenceEquals(a.Price, b.Price)); // True
Console.WriteLine(a == c);                           // True
Console.WriteLine(ReferenceEquals(a, c));             // False
```

Every positional field participates, including future additions. Record equality, constructors, validation and serialization keep their usual behavior. Calling `new` or `with` alone never interns the result.

Importing another quote at the same price leaves the input reference unchanged. Keep the returned quote to use the shared price.

```csharp
var input = new Quote("D", new Price("USD", 1.00m));
_ = batch.Intern(input);
Console.WriteLine(ReferenceEquals(a.Price, input.Price));  // False
var shared = batch.Intern(input);
Console.WriteLine(ReferenceEquals(a.Price, shared.Price)); // True
```

Discarding the result can still populate a strong pool. Use `_ =` as above when you intend only to preload the pool.

## Choose the lifetime

- `CreateStrong()` retains every representative for the life of the context. Use a short scope such as one import. There is no capacity limit.
- `CreateWeak()` allows a representative to disappear when no longer referenced. While a parent lives it keeps its children alive. Dead slots can remain until a sweep or `Trim()`. Neither evicts live values. Trim does not force GC.
- Only live results of the same context can be compared by identity for structural equality. A new context starts a new scope. Incoming children are interned again in that scope before their parent. The returned parent can be a copy. Concurrent calls share the same table.
- Use a separate revision for change detection. After A → B → A the original reference can return. [Memoization](../Memoization/) caches a calculation. A calculation keyed by a weak representative can run again after collection.

## Supported models and diagnostics

Use a single public or internal, top-level, sealed partial positional record class with at least one parameter, no base list, extra members or type parameters. Use plain parameters without modifiers or attributes. All child records must follow the same rules in the same compilation. The application may be a different assembly.

Supported fields are `int`, `long`, `bool`, ordinal strings, `float` and `double` compared by bits, `decimal` compared by all four words, and supported child records. Strings and children can be null. Child order matters. Cycles, paths deeper than 64 record levels and expansions beyond 4,096 visits are rejected. A shared child can be visited through multiple paths.

- **INTERN001** rejects unsupported shapes. Move mutable inputs to immutable values first. If the record needs hidden state or behavior, leave it outside this scope. No adapter is produced for an invalid shape.
- **INTERN002** catches unexpected partial declarations or manual implementations. Remove the competing declaration. Install the generator in the model project if the call fails with CS0311. Keep analyzers enabled.
- Only opt in if equal values can be exchanged. Avoid entities, identity-sensitive persistence and resources. The generator can inspect the shape, not external observations. Manual adapters, disabled diagnostics, reflection and unsafe mutation are outside the guarantee. The generated interface and decimal helpers exist for cross-assembly calls.

In [editor tests](https://github.com/Immutive/Immutive/tree/95fb2b0007e75c496f5fcc84108eae933a0004baba047d65d351ce74027d3611/docs/experiments/interning/reevaluation/report.ja.md), Neovim with roslyn-language-server recovered after edits. With csharp-ls 0.30.0, CS0311 remained after a valid edit. Confirm with `dotnet build` if the editor still reports a missing adapter.

## Run from source

This is a development build for .NET 10 and 11. Copy both project references from [Models.csproj](sample/Models/Models.csproj), adjusting paths. The generator and analyzer run at build time only. No other Immutive product is required. Use the pinned SDK, both runtimes and Python 3 from this directory.

```sh
python3 eng/ci.py
```

The [compiler checks](compiler/Program.cs) test invalid shapes and edits. The [runtime checks](tests/Program.cs) cover collisions, nested imports, concurrency and garbage collection.

## When sharing pays off

In the [#314 comparison](https://github.com/Immutive/Immutive/issues/314), retaining eight price versions used about 377 KB unshared, 159 KB with a strong context and 144 KB with a dedicated set. For small edits with existing child sharing, the strong context increased retention from 49 KB to 71 KB. These are synthetic observations. A correct dedicated set can be faster. Measure repetition, object lifetime, allocations and lookup costs. This API receives already constructed values, so it does not avoid their initial construction.
