# Usage recipes

Use the resolved Immutive.ValueCollections package version and a supported runtime. Examples containing collection expressions require a C# 12-capable compiler. For C# 7.3 consumers, construct lists with `new ValueList<int>(new[] { 1, 2, 3 })` and pass explicitly constructed key/value arrays instead of collection expressions. All examples use the following namespaces:

```csharp
using Immutive.ValueCollections;
using System.Collections.Immutable;
```

## Case-insensitive dictionary with independent snapshots

```csharp
var builder = new ValueDictionaryBuilder<string, int>(
    keyComparer: StringComparer.OrdinalIgnoreCase);
builder.Add("Peak", 120);
var before = builder.Build();
builder["peak"] = 135;
var after = builder.Build();
// before["PEAK"] == 120; after["PEAK"] == 135.
IImmutableDictionary<string, int> standard = after;
standard = standard.SetItem("next", 140);
```

Preserve both key and value comparer objects when converting. Use `after.ToValueFrozenDictionary()` for read-heavy lookup after construction; avoid repeated frozen updates.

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
