# Immutive.ValueCollections

**Compare immutable collections by content.**

Two lists can be equal even if they use different storage. They need the same elements in the same order and the same equality rules. Updates leave the original list intact.

[日本語](README.ja.md) · [API contracts](docs/en/api.md) · [Complexity and memory](docs/en/complexity.md) · [Benchmarks](docs/en/benchmarks.md) · [Quality by version](docs/en/quality.md) · [Development](docs/en/development.md)

## Quick start

In a new .NET 10 console project, save the `.nupkg` from [GitHub Release 1.1.2](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.1.2) in `./packages`. See the [1.1.2 quality report](https://immutive.github.io/Immutive/reports/#Immutive.ValueCollections-1.1.2) for the matching package and checks.

```sh
dotnet package add Immutive.ValueCollections --version 1.1.2 --source ./packages
```

Replace `Program.cs` with the example below. Run `dotnet run` and look for `Immutive.ValueCollections quick start passed.`

First compare the contents of two lists with different storage. Then check that editing a case-insensitive dictionary preserves its earlier snapshot.

Use the `Immutive.ValueCollections` namespace. Targets: `netstandard2.0` and `net10.0`. See [supported environments](docs/en/compatibility.md) for runtime, compiler and analyzer requirements. This example uses C# collection expressions; older compilers can use constructors and arrays.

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
builder.Add("Item", 120);
// Build preserves the builder for subsequent edits.
// Build後もBuilderを再編集できる。
var before = builder.Build();
builder["item"] = 135;
var after = builder.Build();
if (before["item"] != 120 || after["Item"] != 135)
    throw new InvalidOperationException("Snapshot or comparer failed.");

Console.WriteLine("Immutive.ValueCollections quick start passed.");
```

To try the [development example](examples/QuickStart/Program.cs), run `dotnet run --project examples/QuickStart` from this directory.

Additional executable examples: [sorted traversal, builder transfer, external ownership, floating point, and record-based snapshots and caching](examples/Recipes/Recipes.cs). Both QuickStart and these recipes are run against the packed package in CI.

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
| Keep order and duplicates within each group | `IValueLookup<TKey,T>` | `ValueLookup<TKey,T>` |
| Distinct values grouped by key | `IValueMultiMap<TKey,TValue>` | `ValueMultiMap<TKey,TValue>` |
| Priority ordering with FIFO ties | `IValuePriorityQueue<TElement,TPriority>` | `ValuePriorityQueue<TElement,TPriority>` |

List, set, dictionary, ordered dictionary, stack, and queue interfaces extend their matching `System.Collections.Immutable.IImmutable*` interfaces. Both dictionary domains support `IImmutableDictionary`; ordered dictionary equality also includes position. Value equality additionally includes the semantic domain, contents, and equality comparer identity. Array and tree list storage can compare equal; a list and a queue are different domains.

`IValueSortedSet<T>` extends `IValueSet<T>`, and `IValueSortedDictionary<TKey,TValue>` extends `IValueDictionary<TKey,TValue>`. Their `OrderingComparer` defines ascending traversal, and their updates return the corresponding sorted interface. Sorted and hash storage retain the same unordered value equality. See [sorted contracts](docs/en/api.md#sorted-contracts) for ordering policies and implementation choices.

Use `Equals` or `object.Equals` for interface-typed values. The bundled analyzer reports accidental built-in `==` / `!=` reference comparisons as **VC001**. Use `ReferenceEquals` for intentional identity checks. **VC002** reports discarded immutable updates; **VC003** reports discarded snapshot or builder creation via library methods. All three are errors by default. Retain the result or use an explicit discard when intentional. See [diagnostics](docs/en/package.md#analyzer).

To keep both items, use `ValueList<int> values = [1, 2];`. In `new ValueList<int>(new[] { 1 }) { 2 }`, the initializer discards the result of `Add(2)`. The development analyzer reports VC002 on `2`. Release 1.1.2 silently keeps only `1`.

### Choose storage for the workload

- Read-mostly arrays and lists: start with `ValueArray<T>` for indexed reads; use `ValueList<T>` when frequent edits or retained versions make whole-array copies expensive.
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

Run `python3 eng/validate.py`. See [development commands](docs/en/development.md) for focused checks and package verification. Repository policy is in [AGENTS.md](AGENTS.md); decisions and outstanding work are tracked in [Issue #17](https://github.com/Immutive/Immutive/issues/17).

## License and distribution

Versions 1.0.1 and 1.0.2 are unlisted and deprecated on NuGet.org.

Licensed under [Apache-2.0](LICENSE); attribution is in [NOTICE](NOTICE). See [package and installation details](docs/en/package.md).
