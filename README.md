# Immutive.ValueCollections

Immutable .NET collections with explicit value equality and selectable storage.

[日本語](README.ja.md) · [API contracts](docs/en/api.md) · [Complexity and memory](docs/en/complexity.md) · [Benchmarks](docs/en/benchmarks.md) · [Development](docs/en/development.md)

## Quick start

Use the `Immutive.ValueCollections` namespace. The package contains `netstandard2.0` and `net10.0` assets. CI runs .NET 10 and net48 consumers (the latter on the Windows runner's installed Framework), and compiles a .NET Framework 4.7.2 consumer. See [supported environments](docs/en/compatibility.md) for runtime, compiler, and analyzer requirements. This example uses C# collection expressions; older compilers can use constructors and arrays.

```csharp
using Immutive.ValueCollections;

// Compare contents across different list representations.
// 異なる内部表現のListを内容で比較する。
IValueList<int> a = [1, 2, 3];
IValueList<int> b = new ValueList<int>([1, 2, 3]);
if (!a.Equals(b) || a.GetHashCode() != b.GetHashCode())
    throw new InvalidOperationException("List equality failed.");

// Keep the key comparison policy across snapshots.
// スナップショット間でキーの比較規則を維持する。
var builder = new ValueDictionaryBuilder<string, int>(
    keyComparer: StringComparer.OrdinalIgnoreCase);
builder.Add("Peak", 120);
// Build preserves the builder for subsequent edits.
// Build後もBuilderを再編集できる。
var before = builder.Build();
builder["peak"] = 135;
var after = builder.Build();
if (before["peak"] != 120 || after["Peak"] != 135)
    throw new InvalidOperationException("Snapshot or comparer failed.");

Console.WriteLine("Immutive.ValueCollections quick start passed.");
```

The executable example is [examples/QuickStart](https://github.com/Immutive/ValueCollections/blob/main/examples/QuickStart/Program.cs).

Additional executable examples: [sorted traversal, builder transfer, external ownership, floating point, and a fictional chromatography workflow](https://github.com/Immutive/ValueCollections/blob/main/examples/Recipes/Recipes.cs). Both QuickStart and these recipes are run against the packed package in CI.

## Choose a collection

| Need | Interface | Implementations |
|---|---|---|
| Indexed ordered values | `IValueList<T>` | `ValueArray<T>`, `ValueList<T>` |
| Unique unordered values | `IValueSet<T>` | `ValueSet<T>`, `ValueHashSet<T>`, `ValueSortedSet<T>`, `ValueFrozenSet<T>` |
| Unique values with sorted traversal | `IValueSortedSet<T>` | `ValueSortedSet<T>` |
| Unordered key/value associations | `IValueDictionary<TKey,TValue>` | `ValueDictionary`, `ValueHashDictionary`, `ValueSortedDictionary`, `ValueSortedArrayDictionary`, `ValueFrozenDictionary` |
| Key/value associations with sorted key traversal | `IValueSortedDictionary<TKey,TValue>` | `ValueSortedDictionary`, `ValueSortedArrayDictionary` |
| Insertion order is part of the value | `IValueOrderedDictionary<TKey,TValue>` | `ValueOrderedDictionary<TKey,TValue>` |
| LIFO / FIFO | `IValueStack<T>` / `IValueQueue<T>` | `ValueStack<T>` / `ValueQueue<T>` |
| Access at both ends | `IValueDeque<T>` | `ValueDeque<T>` |
| Distinct values grouped by key | `IValueMultiMap<TKey,TValue>` | `ValueMultiMap<TKey,TValue>` |
| Priority ordering with FIFO ties | `IValuePriorityQueue<TElement,TPriority>` | `ValuePriorityQueue<TElement,TPriority>` |

List, set, dictionary, ordered dictionary, stack, and queue interfaces extend their matching `System.Collections.Immutable.IImmutable*` interfaces. Both dictionary domains support `IImmutableDictionary`; ordered dictionary equality also includes position. Value equality additionally includes the semantic domain, contents, and equality comparer identity. Array and tree list storage can compare equal; a list and a queue are different domains.

`IValueSortedSet<T>` extends `IValueSet<T>`, and `IValueSortedDictionary<TKey,TValue>` extends `IValueDictionary<TKey,TValue>`. Their `OrderingComparer` defines ascending traversal, and their updates return the corresponding sorted interface. Sorted and hash storage retain the same unordered value equality. See [sorted contracts](docs/en/api.md#sorted-contracts) for ordering policies and implementation choices.

Use `Equals` or `object.Equals` for interface-typed values. The bundled analyzer reports accidental built-in `==` / `!=` reference comparisons as **VC001**. Use `ReferenceEquals` for intentional identity checks. **VC002** reports discarded immutable updates; **VC003** reports discarded snapshot or builder creation via library methods. All three are errors by default. Retain the result or use an explicit discard when intentional. See [diagnostics](docs/en/package.md#analyzer).

### Choose storage for the workload

- Read-mostly signal arrays and peak lists: start with `ValueArray<T>` for indexed reads; use `ValueList<T>` when frequent edits or retained versions make whole-array copies expensive.
- Editable key/value records with history: start with persistent `ValueDictionary` or `ValueSet`. Their updates share unchanged tree storage. For a single read-mostly snapshot, compare Hash and Frozen variants, including construction cost.
- If sorted traversal is necessary, choose the sorted tree for frequent edits or a sorted array dictionary when positional reads dominate. Use an ordered dictionary only when insertion order is part of the value.
- For multiple edits before a snapshot, compare a builder with repeated immutable updates. A collection used as a cache key also needs stable element equality and a stable comparer; the first hash calculation generally scans its contents.

These are starting choices derived from the [complexity contracts](docs/en/complexity.md), not universal speed rankings. Measure representative data sizes, key/comparer cost, update frequency, and retained history using the [benchmark guide](docs/en/benchmarks.md).

## Construction and updates

Updates return an immutable snapshot. Retain the return value. Builders support repeated edits and preserve previously built snapshots; they are confined to one thread. Use `ToValue*` conversions to preserve existing comparer policies, and select storage using the [complexity specification](docs/en/complexity.md). Builder performance depends on the chosen representation.

List/set/dictionary builders offer `MoveToImmutable()` to return a snapshot and reset the builder to empty; hash tables and exact-size array buffers can transfer without copying. Explicit `UnsafeMoveFrom(ref source)` factories adopt externally allocated arrays, hash sets, and dictionaries under an [exclusive-ownership contract](docs/en/api.md#transfer-external-storage).

Only collection structure is immutable. Elements, keys, and comparison policies must keep stable equality and hash behavior while stored.

For NaN data on .NET Framework, use the explicit [floating-point comparison policy](docs/en/api.md#floating-point-comparison) from the first construction, including external hash tables intended for ownership transfer.

## Agent support

The NuGet package includes `skills/immutive-valuecollections/SKILL.md` and its references. See [package and agent usage](docs/en/package.md) for discovery and installation. Runtime restore alone does not install a skill into every agent.

## Develop

Run `python3 eng/validate.py`. See [development commands](docs/en/development.md) for focused checks and package verification. Repository policy is in [AGENTS.md](https://github.com/Immutive/ValueCollections/blob/main/AGENTS.md); decisions and outstanding work are tracked in [Issue #7](https://github.com/Immutive/ValueCollections/issues/7).

## License and distribution

Licensed under [Apache-2.0](LICENSE); attribution is in [NOTICE](NOTICE). Install the stable package from [NuGet.org](https://www.nuget.org/packages/Immutive.ValueCollections) (`dotnet add package Immutive.ValueCollections`). Verified versioned archives are also available as [GitHub Release assets](https://github.com/Immutive/ValueCollections/releases). See [installation instructions](docs/en/package.md) for both distribution methods. Development packages remain available in CI artifacts.
