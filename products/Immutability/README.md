# Immutive.Immutability

[日本語](README.ja.md)

**Enforce immutability at build time.**

Adding an array to a type marked with `[Immutable]` triggers a warning by default. The message shows which members lead to the array. [Treat warnings as errors](#enforce-the-rules-in-your-build) to fail the build when a type breaks the immutability rules or the analyzer cannot verify it.

## Try it in a new project

Immutive.Immutability 1.1.0 works on its own. It needs no runtime library or other Immutive package. See [checks and limitations](https://github.com/Immutive/Immutive/blob/main/products/Immutability/quality/README.md#v110).

- Download the `.nupkg` from [GitHub Release 1.1.0](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.1.0) and check the SHA-256 in the release notes.
- To build from source, run `dotnet pack src/Immutive.Immutability -c Release -o ./bin/feed` in this version’s `products/Immutability/` with .NET SDK 11.0.101.

The new attributes live in their own namespace. [Upgrade from 1.0.1 or the preview](#upgrade-from-101) before enabling them.

For the [published alpha](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0-alpha.1), follow the [alpha instructions](https://immutive.github.io/Immutive/Immutability/v/1.0.0-alpha.1/).

In an empty working directory, copy `Immutive.Immutability.1.1.0.nupkg` into `local-feed/`.

Create these two files next to `local-feed/`. Use `net10.0` with SDK 10.0.405 or `net11.0` with SDK 11.0.101.

**Demo.csproj**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <LangVersion>14.0</LangVersion>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Immutive.Immutability" Version="1.1.0" PrivateAssets="all" />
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

| Type | Diagnostic and message |
|---|---|
| `OptedIn` | **IMM001** `OptedIn contains mutable state at OptedIn.Items (array int[])` |
| `View` | **IMM002** `View contains state whose immutability is unknown at View.Items (unverified type IReadOnlyList<int>)` |
| `Snapshot` | Neither warning is expected. |

The path after `at` leads to the cause. The reason appears in parentheses. The elements in `OptedIn.Items` can change. The declared type of `View.Items` leaves the implementation’s immutability unknown.

Change the member types in `OptedIn` and `View` to `ImmutableArray<int>` and rebuild to clear both warnings. The analyzer checks elements too. An `ImmutableArray<byte>` passes, while an `ImmutableArray<byte[]>` triggers IMM001.

**Fix a nested member.** Suppose two records, `Job` and `Team`, are marked with `[Immutable]`. The type of `Job.Teams` is `ImmutableArray<Team>`, and the type of `Team.Targets` is `double[]`. In the warning on `Job`, the `<T>` in `Job.Teams<T>.Targets` refers to the element type `Team`. Change `Targets` to `ImmutableArray<double>` and copy the array of weekly targets `targets` with `ImmutableArray.CreateRange(targets)`. Reusing the buffer now leaves the saved targets intact.

For an existing project, add the `PackageReference` above and keep your current sources when adding the local folder. The sample’s `--source` restricts that restore to one directory.

### Reuse an input buffer without changing saved settings

Restore the original `Models.cs` with `int[]` and `IReadOnlyList<int>`, then add `Program.cs` below. The loader saves a slot count of 7, then reuses its input. Check which records still show 7.

```csharp
using System;
using System.Collections.Immutable;
using System.Linq;
using Immutive.Immutability;

[Immutable] sealed record ShallowRows(ImmutableArray<int[]> Rows); // IMM001
[Immutable] sealed record SavedRows(ImmutableArray<ImmutableArray<int>> Rows); // OK

static class Program
{
    static void Main()
    {
        int[] slots = [7];
        var direct = new OptedIn(slots);
        var view = new View(Array.AsReadOnly(slots));
        var saved = new Snapshot(ImmutableArray.CreateRange(slots));

        int[][] rows = [slots];
        var shallow = new ShallowRows(ImmutableArray.CreateRange(rows));
        var deep = new SavedRows(rows.Select(row => ImmutableArray.CreateRange(row)).ToImmutableArray());

        rows[0] = [21];
        slots[0] = 13;
        Console.WriteLine($"{direct.Items[0]} {view.Items[0]} {saved.Items[0]}");
        Console.WriteLine($"{shallow.Rows[0][0]} {deep.Rows[0][0]}");
    }
}
```

```sh
dotnet run --project Demo.csproj --no-restore -p:OutputType=Exe
```

```text
13 13 7
13 7
```

The first line shows that the array and its read-only view both expose the new value. Copy the input once with `ImmutableArray.CreateRange` when loading the settings. Later history entries can share that snapshot.

On the second line, replacing a row with `[21]` leaves both saved collections intact. But `ShallowRows.Rows<T>` still points to the original row, so writing 13 through `slots` changes its contents. For mutable rows, snapshot each row and the outer collection. Remove `Program.cs` before continuing.

### Enforce the rules in your build

Restore the original `Models.cs` and add these settings to a file named `.editorconfig` next to `Demo.csproj`.

```ini
[*.cs]
dotnet_diagnostic.IMM001.severity = error
dotnet_diagnostic.IMM002.severity = error
```

If you use other analyzers, check for duplicate diagnostic IDs. These settings also affect any other rules that use `IMM001` or `IMM002`.

The original example now fails to build with errors on `OptedIn` and `View`. Change both `Items` members to `ImmutableArray<int>` and the build succeeds.

The build enforces the [static decision rules](#static-decision-rules). It trusts the internals of types you mark with `[AssumeImmutable]`.

## Definition of immutability

**Immutable** means that the logical value of an instance stays the same after construction. A `readonly` field provides shallow protection against reassignment. Someone holding the same array can still change its contents. The analyzer checks for deep immutability by following elements and referenced objects.

### Formal definition

First fix what counts as a value under the contract of type `T`. A list represents the ordered sequence of its elements’ values, including the contents of any arrays they contain. Implementation details such as a cache that cannot affect the value are excluded.

| Symbol | Meaning |
|---|---|
| `Init(T)` | All pairs of an instance and its state immediately after valid construction. For an interface, this includes every conforming implementation. |
| `Reach(x, s₀)` | All states reachable from `s₀` by a finite sequence of permitted operations while the same `x` remains live. This includes operations through aliases and on other threads. |
| `V_T(x, s)` | The logical value of `x` in state `s`. Equality compares these values independently of how `Equals` is implemented. |

A type is immutable exactly when the following invariant holds for every instance in every reachable state. Assigning another value to a variable does not itself mutate the original `x`.

```text
Immutable(T) ⇔ ∀ (x, s₀) ∈ Init(T), ∀ s ∈ Reach(x, s₀),
                 V_T(x, s) = V_T(x, s₀)
```

**Counterexample.** Store an array `a = [1]` in a list. A caller can write `a[0] = 2` through the original reference. The same list’s logical value changes from `[[1]]` to `[[2]]`. Calling `IImmutableList<int>.Add(2)` returns a new list and preserves the original list’s value.

## Static decision rules

The analyzer approximates the invariant using declared types and fields. A clean result is conditional on the contracts and assumptions below. It does not prove the formula for all executions.

For each type selected by `[Immutable]` or the [assembly default](#check-new-types-by-default), use the first applicable row. The analyzer reports at most one warning per type, on the type name. When mutable and unknown state coexist, IMM001 takes precedence. The message shows one cause. Rebuild after each fix to check for other causes. For very complex types, the diagnostic can omit the expanded type name while retaining the path and reason.

| Result | Condition |
|---|---|
| **IMM001** Mutable | Writable instance fields, auto-properties with a `set` accessor, field-like instance events, writable `ref` fields, arrays or known mutable collections. |
| **IMM002** Unknown | Unrecognized types, unresolved type arguments, unsealed classes, classes with a base other than `object`, `readonly ref readonly` fields or traversal limits. |
| No warning | All inspected state passes under the rules and any explicit assumptions. |

Order the outcomes as `OK < IMM002 < IMM001`. For `[Immutable]`, take the maximum of the **type’s own result** and those of its instance fields. A struct or a `sealed` class deriving directly from `object` starts at `OK`. Other types start at `IMM002`, including unsealed classes with no fields. A reassignable `ref readonly` field triggers `IMM001`.

For recognized containers and trusted types outside the selection, take the maximum over all type arguments, including those on enclosing types, in place of checking internal fields. With no type arguments the result is `OK`.

Let `D(T)` denote the result for type `T` within the traversal limits.

```text
D(IImmutableDictionary<K, V>) = max(D(K), D(V))
D(IImmutableDictionary<int, byte[]>) = max(OK, IMM001) = IMM001
```

For structs and classes marked `[Immutable]`, the analyzer inspects private instance fields too. It conservatively flags a writable cache even if the cache never changes the logical value. A path reaching depth 64 or a traversal exceeding 4,096 distinct inspected types, including the root, containers and explicitly trusted types, yields an unknown result.

Within one check, a type already visited at the same or a shallower depth contributes only once, stopping recursion. Static state, arbitrary getter behavior, ownership, unsafe operations, thread safety and the absence of reference cycles are outside the check.

## Recognized types

The analyzer accepts enums and the following scalar types. For `Nullable<T>`, it checks `T`.

`bool`, `char`, `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `float`, `double`, `decimal`, `string`, `Guid`, `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset`, `TimeSpan`

### Snapshots

For the declared types below, the analyzer accepts the collection’s snapshot contract and recursively checks **every type argument**. This includes dictionary keys and values and queue priorities as well as elements. For example, `IImmutableList<int>` passes and `IImmutableList<int[]>` triggers IMM001.

| System.Collections.Immutable | Types |
|---|---|
| Concrete | `ImmutableArray<T>`, `ImmutableList<T>`, `ImmutableStack<T>`, `ImmutableQueue<T>`, `ImmutableHashSet<T>`, `ImmutableSortedSet<T>`, `ImmutableDictionary<TKey, TValue>`, `ImmutableSortedDictionary<TKey, TValue>` |
| Interfaces | `IImmutableList<T>`, `IImmutableStack<T>`, `IImmutableQueue<T>`, `IImmutableSet<T>`, `IImmutableDictionary<TKey, TValue>` |

| Immutive.ValueCollections 1.x | Concrete | Interfaces |
|---|---|---|
| Shared | — | `IValueCollection<T>`, `IValueSequence<T>` |
| Lists | `ValueArray<T>`, `ValueList<T>` | `IValueList<T>` |
| Stacks and queues | `ValueStack<T>`, `ValueQueue<T>`, `ValueDeque<T>` | `IValueStack<T>`, `IValueQueue<T>`, `IValueDeque<T>` |
| Sets | `ValueSet<T>`, `ValueHashSet<T>`, `ValueFrozenSet<T>`, `ValueSortedSet<T>` | `IValueSet<T>`, `IValueSortedSet<T>` |
| Dictionaries | `ValueDictionary<TKey, TValue>`, `ValueHashDictionary<TKey, TValue>`, `ValueFrozenDictionary<TKey, TValue>`, `ValueSortedDictionary<TKey, TValue>`, `ValueSortedArrayDictionary<TKey, TValue>`, `ValueOrderedDictionary<TKey, TValue>` | `IValueDictionary<TKey, TValue>`, `IValueSortedDictionary<TKey, TValue>`, `IValueOrderedDictionary<TKey, TValue>` |
| Frequencies | `ValueMultiSet<T>` | `IValueMultiSet<T>` |
| Groups | `ValueLookup<TKey, T>` | `IValueLookup<TKey, T>` |
| Multimaps | `ValueMultiMap<TKey, TValue>` | `IValueMultiMap<TKey, TValue>` |
| Priority queues | `ValuePriorityQueue<TElement, TPriority>` | `IValuePriorityQueue<TElement, TPriority>` |

The declared type matters. For a field of type `IImmutableList<T>`, the analyzer assumes the implementation honors that contract and comparers remain stable. A custom class used as the declared type gains no automatic trust from implementing the interface or having `Immutable` in its name.

### Mutable collections

The following types trigger IMM001 regardless of their type arguments. Store the snapshot after building it.

| Namespace | Types |
|---|---|
| `System.Collections.Generic` | `List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>`, `Stack<T>` |
| `System.Collections.Immutable` | `ImmutableArray<T>.Builder`, `ImmutableList<T>.Builder`, `ImmutableHashSet<T>.Builder`, `ImmutableSortedSet<T>.Builder`, `ImmutableDictionary<TKey, TValue>.Builder`, `ImmutableSortedDictionary<TKey, TValue>.Builder` |
| `Immutive.ValueCollections` 1.x | `ValueListBuilder<T>`, `ValueSetBuilder<T>`, `ValueDictionaryBuilder<TKey, TValue>`, `ValueOrderedDictionaryBuilder<TKey, TValue>`, `ValueStackBuilder<T>`, `ValueQueueBuilder<T>`, `ValueDequeBuilder<T>`, `ValueMultiMapBuilder<TKey, TValue>`, `ValuePriorityQueueBuilder<TElement, TPriority>` |
| `Immutive.ValueCollections` 1.1.0 | `ValueLookupBuilder<TKey, T>`, `ValueMultiSetBuilder<T>` |

Use ValueCollections 1.1.0 with Immutability 1.0.1 or later for ValueLookup and ValueMultiSet. Immutability 1.0.0 does not recognize these types. Standard `ILookup<TKey, T>` remains unverified.

## Declaring an assumption

**An incorrect assertion can hide mutable state.** `[AssumeImmutable]` skips inspection of a type’s internals. It never freezes or validates objects at runtime. Prefer `[Immutable]` when the analyzer can inspect your implementation.

- Apply `[AssumeImmutable]` to a class, struct or interface. For an interface, you vouch for every implementation supplied through it.
- For external types, add `[assembly: AssumeImmutable(typeof(ExternalType))]` in the consumer. Use `typeof(Box<int>)` for that exact type or `typeof(Box<>)` for every construction of the generic type.

Assumptions apply only in the current compilation. Derived types and implementing classes do not inherit them. `[Immutable]` takes precedence. Type arguments still undergo inspection, and assumptions cannot override arrays or recognized mutable types.

### Try a different type argument

Replace `Models.cs` with this file and rebuild. Even when you trust `Version`, `PartId` and `KeyValuePair` itself, the analyzer still catches an array in the value slot.

```csharp
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Immutive.Immutability;

[assembly: AssumeImmutable(typeof(Version))]
[assembly: AssumeImmutable(typeof(KeyValuePair<,>))]

[AssumeImmutable] sealed record PartId(string Text);

[Immutable] sealed record Catalog(IImmutableList<PartId> Parts, Version Revision); // OK
[Immutable] sealed record Entry(KeyValuePair<PartId, int> Pair); // OK
[Immutable] sealed record BufferEntry(KeyValuePair<PartId, byte[]> Pair); // IMM001
[Immutable] sealed record OpenCatalog(IReadOnlyList<PartId> Parts); // IMM002
[Immutable] sealed record Draft(ImmutableList<PartId>.Builder Parts); // IMM001
```

`Catalog` and `Entry` produce no warnings. The array in `BufferEntry` and the builder in `Draft` are mutable, so both trigger IMM001. `OpenCatalog` triggers IMM002 because the analyzer cannot verify that the list itself stays unchanged.

## Check new types by default

In `1.1.0`, replace `Models.cs` above with this example and rebuild. Catch an editable draft stored in history even when you omit `[Immutable]` on new models.

```csharp
using System.Collections.Immutable;
using Model = Immutive.Immutability.ModelContracts;

[assembly: Model.ByDefault]

sealed record Line(int[] Quantities);                     // IMM001
[Model.Mutable] sealed record Draft(int[] Quantities);     // skipped
sealed record History(Draft Editor);                      // IMM001
sealed record Snapshot(ImmutableArray<int> Quantities);   // OK
sealed record Saved(Snapshot Value);                      // OK
```

IMM001 identifies the paths to `Line.Quantities` and `History.Editor`. Mark an editing type with `[Model.Mutable]` to skip checking that type on its own. Storing it still triggers IMM001, even with `[AssumeImmutable]`. The conflicting declaration `[Immutable, Model.Mutable]` triggers IMM001 on the type. For history, copy the quantities with `ImmutableArray.CreateRange(draft.Quantities)` and store a `Snapshot`.

- The assembly attribute selects classes, structs and records in this compilation. Nested types are independent. All parts of a partial type contribute to its state. The default skips static classes, interfaces, enums, delegates and generated-only types as inspection roots.
- The analyzer also inspects selected types reached through fields. `[AssumeImmutable]` cannot bypass this inspection. The default does not select types in referenced assemblies. A type marked `[Model.Mutable]` in its own DLL still triggers IMM001 when stored, even if the consumer declares it trusted. A DLL’s `[Immutable]` marker does not establish trust in a consumer.
- Remove the assembly attribute to start checks only at types marked `[Immutable]`. The same warning severity settings apply. Use Immutive.Purity separately to check whether calculations read the clock or other external state.

## Adoption

### Upgrade from 1.0.1

1. Change the package to `1.1.0` and rebuild the original source. Checks still start at `[Immutable]` until you opt in. The generated names in the namespace remain `ImmutableAttribute` and `AssumeImmutableAttribute`. Your own `Mutable` or `ImmutableByDefault` attributes do not select these checks.
2. To try the feature, alias the new namespace as shown above. If `Model` is in use, pick another alias or use `[assembly: global::Immutive.Immutability.ModelContracts.ByDefault]` and `[global::Immutive.Immutability.ModelContracts.Mutable]`. Expect IMM001 only on `Line` and `History`.
3. When migrating from the `1.1.0-alpha.1` preview, replace Immutive's `[assembly: ImmutableByDefault]` with `[assembly: Model.ByDefault]` and `[Mutable]` with `[Model.Mutable]`. The original spelling can compile against an unrelated attribute. Upgrade analyzers in consumers before updating dependencies. Use Purity `1.0.0-beta.7` or later for the new markers. Remove both new markers and the alias before returning to 1.0.1.

**Upgrade order for multiple projects**  First review `AssumeImmutable` declarations for external types and copy mutable values before storing them. Updating the consumer alone will not flag an explicitly trusted type if its old DLL carries no exclusion. Update Purity first if present (beta.7 or later). Upgrade Immutability to 1.1.0 in consumers before updating their dependencies. Aliases from 1.1.0-beta.1 work unchanged. Older analyzers can miss a new exclusion on a dependency that the consumer explicitly trusts. Confirm that storing the draft produces IMM001 and replacing it with a copy clears the warning. Roll back in reverse order.

### Migrate from the prototype

The generator defines all attributes as `internal` types in the consuming assembly's `Immutive.Immutability` namespace. If the prototype's global attribute remains in scope, `[Immutable]` can still bind to it after adding `using Immutive.Immutability;`. An array can then go undetected.

1. Apply `[global::Immutive.Immutability.ImmutableAttribute]` to the `OptedIn` example above. Check that the array triggers IMM001.
2. Remove the old declaration. Switch back to `[Immutable]` and confirm the same diagnostic.
3. Change `Items` to `ImmutableArray<int>` and check that the warning disappears.

### Use other analyzers

Qualify the attribute if another attribute with the same name causes CS0104. Avoid using Apex.Analyzers.Immutable 1.2.7 in the same project. Its IMM001 and IMM002 have different meanings. Even with fully qualified attributes, a severity setting in the same file affects both analyzers. Setting it to `none` suppresses both.

### Check your build environment

We tested C# 14 command-line builds on Linux and Windows with .NET SDK 10.0.405 (net10.0) and 11.0.101 (net11.0). In a separate C# 13 test Roslyn 4.14.0 loaded the analyzer and 4.13.0 reported CS9057.

We also edited a C# 13 sample in Visual Studio 2022 17.14 (Windows, net8.0) and VS Code 1.151.1 (Linux, C# extension 11.10.7, net10.0). Before saving, switching to an array produced IMM001, switching to `IReadOnlyList<int>` produced IMM002 and reverting to `ImmutableArray<int>` cleared the warning. Other editor and extension combinations may behave differently.

### v1 contract and migration

The attributes from 1.0.1 keep their original behavior. The last two rows are new in 1.1.0.

| Generated attribute | Supported placement | Effect |
|---|---|---|
| `ImmutableAttribute()` | Class or struct, including records | Check the declared type's fields. |
| `AssumeImmutableAttribute()` | Class, struct or interface | Take responsibility for the type's internals. |
| `AssumeImmutableAttribute(Type)` | Assembly | Trust the named type in this compilation. |
| `ModelContracts.ByDefaultAttribute()` | Assembly | Check eligible types by default. |
| `ModelContracts.MutableAttribute()` | Class or struct, including records | Skip the type as a root. Storing it still triggers a diagnostic. |

Use the combinations above. For example, a parameterless assembly attribute grants no trust. Roslyn loads the generator and analyzer classes. Consumer code need not call them.

To migrate from a 1.0.0 Alpha or Beta, update the package version and rebuild. Revisiting a type by a shorter path after counting 4,096 distinct types no longer exceeds the limit. An unsigned assembly with the standard immutable collections' name is now unverified. Check the provenance of dependencies separately. In particular, the analyzer identifies ValueCollections by assembly name, major version and type name.

Review what `Lazy<T>` captures. A deferred calculation that reads a changing exchange rate can give a different result for the same original data. Prefer storing a snapshot when the rate becomes known. The checks exclude generated-only declarations, builds with diagnostics disabled and the behavior of arbitrary getters. On a partial type, place `[Immutable]` on a hand-written declaration so the diagnostic can appear there.
