# Usage recipes

Use the resolved Immutive.ValueCollections package version and a supported runtime. Examples containing collection expressions require a C# 12-capable compiler. For C# 7.3 consumers, construct lists with `new ValueList<int>(new[] { 1, 2, 3 })` and pass explicitly constructed key/value arrays instead of collection expressions. All examples use the following namespaces:

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using Immutive.ValueCollections;
using System.Collections.Immutable;
```

## Case-insensitive dictionary with independent snapshots

```csharp
var builder = new ValueDictionaryBuilder<string, int>(
    keyComparer: StringComparer.OrdinalIgnoreCase);
builder.Add("Item", 120);
var before = builder.Build();
builder["item"] = 135;
var after = builder.Build();
// before["ITEM"] == 120; after["ITEM"] == 135.
IImmutableDictionary<string, int> standard = after;
standard = standard.SetItem("next", 140);
```

Preserve both key and value comparer objects when converting. Use `after.ToValueFrozenDictionary()` for read-heavy lookup after construction; avoid repeated frozen updates.

## Move completed construction buffers

```csharp
var builder = new ValueSetBuilder<int>(ValueSetStorage.Hash);
builder.Add(1);
builder.Add(2);
IValueSet<int> snapshot = builder.MoveToImmutable();
builder.Add(3);
// snapshot contains 1 and 2; the reset builder contains only 3.

var owned = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
{
    ["A"] = 1
};
var map = ValueHashDictionary<string, int>.UnsafeMoveFrom(ref owned);
owned.Add("later", 2);
// map retains key comparer and only A; owned is a separate dictionary containing later.
```

Use the unsafe factory only when no other code can modify the transferred object through an alias. The source variable's reset alone does not establish that condition. Immutable snapshots cache hashes, so external mutation can also invalidate their use as keys. List builder moves can copy when its Array buffer has spare capacity; inspect the package's complexity table before assuming O(1).

## Floating-point NaN values on Framework

```csharp
var floatingPolicy = FloatingPointComparers.Double;
var ownedSamples = new HashSet<double>(floatingPolicy) { double.NaN, 0d };
var samples = ValueHashSet<double>.UnsafeMoveFrom(ref ownedSamples);
var equivalent = new ValueSet<double>(new[] { -0d, double.NaN }, floatingPolicy);
bool sameSamples = samples.Equals(equivalent);
// sameSamples is true; the snapshots also have the same content hash.
```

The policy treats all NaN payloads as equal and gives them the same hash, including on Framework. Use `Single` for float, or the corresponding `NullableDouble`/`NullableSingle` property for nullable elements. Build the BCL table with the policy before moving it; adoption retains its existing buckets. Ownership preconditions remain applicable. The comparers for object, tuples, or application types must account for their own fields.

## Sorted traversal through an interface

```csharp
var keyPolicy = StringComparer.OrdinalIgnoreCase;
var descending = Comparer<string>.Create((left, right) => keyPolicy.Compare(right, left));
IValueSortedDictionary<string, int> sorted = new ValueSortedArrayDictionary<string, int>(
    new[] { new KeyValuePair<string, int>("a", 1), new KeyValuePair<string, int>("C", 3) },
    descending, keyPolicy);
IValueDictionary<string, int> ordinary = sorted;
IImmutableDictionary<string, int> standardSorted = sorted;
IValueSortedDictionary<string, int> updated = sorted.SetItem("b", 2);
var tree = updated.ToValueSortedDictionary();
// updated.Keys and tree.Keys are C, b, a; sorted still contains only C and a.
// ReferenceEquals(tree.OrderingComparer, descending) is true.
bool sameValue = ordinary.Equals(new ValueHashDictionary<string, int>(sorted, keyPolicy));
// sameValue is true: sorting does not create a separate equality domain.

IValueSortedSet<int> values = new ValueSortedSet<int>(new[] { 3, 1, 2 });
IValueSortedSet<int> more = values.Add(0);
// more enumerates 0, 1, 2, 3 and is also an IValueSet<int> and IImmutableSet<int>.
```

Require stable, compatible ordering and equality policies. Updates through either base interface still produce sorted snapshots; use the sorted interface to retain that return type statically. Use `ToBuilder()` for repeated updates: sorted sources select `Sorted`, while a built-in `ValueSortedArrayDictionary` selects `SortedArray`.

## Multimap copy without changing the value type

```csharp
IValueMultiMap<string, int> source = new ValueMultiMap<string, int>(
    [new("a", 1), new("a", 1), new("a", 2)]);
ValueMultiMap<string, int> copy = source.ToValueMultiMap();
// copy.Count == 1; copy.PairCount == 2.
```

The multimap enumerates groups of sets, while its constructor accepts flat pairs. Use the domain-specific conversion to copy an existing multimap.

## Priority queue with safe absence handling

```csharp
IValuePriorityQueue<string, int> queue =
    ValuePriorityQueue<string, int>.Empty
        .Enqueue("later", 2).Enqueue("first", 1).Enqueue("tie", 1);
if (queue.TryDequeue(out var element, out var priority, out var remainder))
{
    Console.WriteLine($"{element}: {priority}");
    queue = remainder;
}
// First removal is ("first", 1); the next is ("tie", 1).
```

Always inspect the Boolean. Element and priority can be null/default on failure. The remainder is still the original snapshot in that case.
