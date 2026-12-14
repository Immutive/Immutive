# Immutive.ValueCollections

Immutable .NET collections with explicit value equality and selectable storage.

[日本語](README.ja.md) · [API contracts](docs/en/api.md) · [Complexity and memory](docs/en/complexity.md) · [Development](docs/en/development.md)

## Quick start

Target .NET 10 and use the `Immutive.ValueCollections` namespace. Development packages are produced by the repository validation command.

```csharp
using Immutive.ValueCollections;

IValueList<int> a = [1, 2, 3];
IValueList<int> b = new ValueList<int>([1, 2, 3]);
if (!a.Equals(b) || a.GetHashCode() != b.GetHashCode())
    throw new InvalidOperationException("List equality failed.");

var builder = new ValueDictionaryBuilder<string, int>(
    keyComparer: StringComparer.OrdinalIgnoreCase);
builder.Add("Peak", 120);
var before = builder.Build();
builder["peak"] = 135;
var after = builder.Build();
if (before["peak"] != 120 || after["Peak"] != 135)
    throw new InvalidOperationException("Snapshot or comparer failed.");

Console.WriteLine("Immutive.ValueCollections quick start passed.");
```

The executable example is [examples/QuickStart](https://github.com/Immutive/ValueCollections/blob/main/examples/QuickStart/Program.cs).

## Choose a collection

| Need | Interface | Implementations |
|---|---|---|
| Indexed ordered values | `IValueList<T>` | `ValueArray<T>`, `ValueList<T>` |
| Unique unordered values | `IValueSet<T>` | `ValueSet<T>`, `ValueHashSet<T>`, `ValueSortedSet<T>`, `ValueFrozenSet<T>` |
| Unordered key/value associations | `IValueDictionary<TKey,TValue>` | `ValueDictionary`, `ValueHashDictionary`, `ValueSortedDictionary`, `ValueSortedArrayDictionary`, `ValueFrozenDictionary` |
| Insertion order is part of the value | `IValueOrderedDictionary<TKey,TValue>` | `ValueOrderedDictionary<TKey,TValue>` |
| LIFO / FIFO | `IValueStack<T>` / `IValueQueue<T>` | `ValueStack<T>` / `ValueQueue<T>` |
| Access at both ends | `IValueDeque<T>` | `ValueDeque<T>` |
| Distinct values grouped by key | `IValueMultiMap<TKey,TValue>` | `ValueMultiMap<TKey,TValue>` |
| Priority ordering with FIFO ties | `IValuePriorityQueue<TElement,TPriority>` | `ValuePriorityQueue<TElement,TPriority>` |

List, set, dictionary, ordered dictionary, stack, and queue interfaces extend their matching `System.Collections.Immutable.IImmutable*` interfaces. Both dictionary domains support `IImmutableDictionary`; ordered dictionary equality also includes position. Value equality additionally includes the semantic domain, contents, and equality comparer identity. Array and tree list storage can compare equal; a list and a queue are different domains.

Use `Equals` or `object.Equals` for interface-typed values. The bundled analyzer reports accidental built-in `==` / `!=` reference comparisons as **VC001**. Use `ReferenceEquals` for intentional identity checks.

## Construction and updates

Updates return an immutable snapshot. Retain the return value. Builders support repeated edits and preserve previously built snapshots; they are confined to one thread. Use `ToValue*` conversions to preserve existing comparer policies, and select storage using the [complexity specification](docs/en/complexity.md). Builder performance depends on the chosen representation.

Only collection structure is immutable. Elements, keys, and comparison policies must keep stable equality and hash behavior while stored.

## Agent support

The NuGet package includes `skills/immutive-valuecollections/SKILL.md` and its references. See [package and agent usage](docs/en/package.md) for discovery and installation. Runtime restore alone does not install a skill into every agent.

## Develop

Run `python3 eng/validate.py`. See [development commands](docs/en/development.md) for focused checks and package verification. Repository policy is in [AGENTS.md](https://github.com/Immutive/ValueCollections/blob/main/AGENTS.md); decisions and outstanding work are tracked in [Issue #7](https://github.com/Immutive/ValueCollections/issues/7).

## Distribution status

This repository produces development artifacts. A release license and distribution destination must be selected before publishing a package.
