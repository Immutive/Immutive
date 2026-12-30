# API contracts

[日本語](../ja/api.md) · [README](../../README.md) · [Complexity](complexity.md)

## Standard immutable interfaces

| Value contract | Standard contract | Value domain |
|---|---|---|
| `IValueList<T>` | `IImmutableList<T>` | Ordered elements |
| `IValueSet<T>` | `IImmutableSet<T>`; also `IReadOnlySet<T>` in the .NET 10 asset | Unordered distinct elements |
| `IValueSortedSet<T>` | Via `IValueSet<T>`: `IImmutableSet<T>` | Same unordered set domain; sorted traversal |
| `IValueDictionary<TKey,TValue>` | `IImmutableDictionary<TKey,TValue>` | Unordered associations |
| `IValueSortedDictionary<TKey,TValue>` | Via `IValueDictionary<TKey,TValue>`: `IImmutableDictionary<TKey,TValue>` | Same unordered dictionary domain; sorted key traversal |
| `IValueOrderedDictionary<TKey,TValue>` | `IImmutableDictionary<TKey,TValue>` | Associations in insertion order |
| `IValueStack<T>` | `IImmutableStack<T>` | Top-to-bottom elements |
| `IValueQueue<T>` | `IImmutableQueue<T>` | Dequeue-order elements |

Each semantic domain exposes its `IEquatable<IValue...>` contract; sorted interfaces inherit the base set or dictionary equality contract. Update members on value interfaces return the value interface; invoking the standard interface returns the standard interface with the same immutable value implementation behind it.

Concrete classes implement the value and standard operations, using explicit interface implementations where return types differ. Use an `IValueList<T>` / `IImmutableList<T>` variable for the complete standard surface; a concrete class need not expose every member as a public instance method. Interfaces contain no default implementations. External implementations must provide every required value and inherited standard member, including comparison policies and bulk operations. See [target-specific compatibility](compatibility.md).

List and unordered-dictionary bulk extensions also support concrete-type calls when the concrete class has no matching instance member. Their interface members and extensions share the same operation contracts. Ordered dictionaries expose their bulk operations on both the concrete type and the value interface.

`IValueCollection<T>` is a common collection marker; `IValueSequence<T>` also exposes the element equality policy. Neither defines cross-domain equality. All built-in snapshots are reference types: `default` is null, and `Empty` is a non-null empty value.

## Sorted contracts

Use `IValueSortedSet<T> : IValueSet<T>` when a set must expose sorted traversal, and `IValueSortedDictionary<TKey,TValue> : IValueDictionary<TKey,TValue>` when a dictionary must expose sorted key traversal. `ValueSortedSet` implements the former; `ValueSortedDictionary` and `ValueSortedArrayDictionary` implement the latter. Storage determines [operation costs](complexity.md).

`OrderingComparer` defines ascending enumeration; reversing the comparer produces descending natural order. Dictionary entries, `Keys`, and `Values` follow the same key order. Update members declared on a sorted interface return that sorted interface and retain ordering and equality comparer instances. Calls through base value or standard immutable interfaces have the corresponding base return type, while the returned object retains the sorted contract. The general dictionary `Update` and `GetOrAdd` extensions also return `IValueDictionary`; they preserve the runtime representation.

`IValueSortedList` is not part of the API: the positional `Insert`, `SetItem`, and append operations of `IValueList` do not express insertion constrained by a sorting policy. .NET's [`SortedList<TKey,TValue>`](https://learn.microsoft.com/dotnet/api/system.collections.generic.sortedlist-2) is a dictionary; choose `IValueSortedDictionary` with `ValueSortedArrayDictionary` for compact array-based sorted dictionary storage.

## Equality and hashing

- Values must belong to the same closed semantic domain. Lists compare across array/tree storage, and sets/maps compare across their storage implementations.
- Equal values use the identical equality comparer instances (`ReferenceEquals`), including independent key/value comparers for maps. Distinct custom comparer objects are distinct domains even if sample comparisons agree.
- List, stack, queue, deque, and ordered-map equality includes order. Set and ordinary dictionary equality does not.
- Sorted set/map ordering changes representation and enumeration order, but not value identity. Sorted and hash implementations with equal contents and identical equality comparer instances compare equal and have the same hash code. Priority queue ordering identity participates in equality because it determines observable dequeue behavior.
- `object.Equals`, typed `Equals`, and `GetHashCode` agree for conforming implementations. Equal contents do not imply equal values across different domains or comparer identities.
- Collection hash codes are cached and process-local. Do not persist them or use them as cryptographic digests.
- Elements, keys, and comparers must remain stable for equality and hashing. Snapshot construction does not deep-clone element objects. Comparers must be immutable, thread-safe, satisfy equality/hash laws, and treat null only as equal to null with hash zero.

Use `Equals` for interface-typed values. Same-concrete-type `==` operators implement value equality. Built-in reference comparisons through interfaces, object, or generic constraints may bypass those operators; VC001 detects statically identifiable cases. It follows built-in reference and boxing conversions, including nullable external struct collections.

Tuple `==` and `!=` choose an operator for each element. An interface-typed collection element can therefore use reference equality; VC001 also checks these comparisons, including nested and nullable tuples. It follows known collection elements through standard tuple conversions. Use `object.Equals(leftTuple, rightTuple)` for tuple value equality. For intentional identity checks, compare the collection elements explicitly with `ReferenceEquals`.

Null comparisons, explicit `Equals`/`ReferenceEquals` calls, and user-defined equality operators are allowed. A user-defined conversion to a different non-collection value ends this tracking. The analyzer cannot recover provenance after a value has been stored in an untyped object variable or through dynamic dispatch.

## Comparison policies

`ToValue*` conversions preserve comparer instances from supported value sources. Specifying one comparer overrides only that policy; unspecified policies remain inherited. An explicit null for an optional nullable comparer means the same as omitting it. To reset an inherited policy, pass `EqualityComparer<T>.Default` explicitly. Required non-null comparer arguments reject null with `ArgumentNullException` and produce standard compiler warnings when nullable analysis is enabled. Changing equality may collapse entries; conflicting values for the same resulting dictionary key throw.

Sorted conversions inherit `OrderingComparer` from any corresponding `IValueSortedSet<T>` or `IValueSortedDictionary<TKey,TValue>` source, including external implementations, unless a different ordering is supplied.

Constructor defaults are explicit:

| Constructor family | Omitted policies | Explicit null |
|---|---|---|
| List, array, stack, queue, deque | Inherit equality from an `IValueSequence<T>` input, otherwise default | Same as omission |
| Set, hash set, frozen set | Default equality | Required comparer rejects null |
| Dictionary, hash dictionary, frozen dictionary, ordered dictionary | Default key and value equality | Required key comparer rejects null; optional value comparer uses default |
| Sorted set and sorted dictionaries | Default ordering and equality | Required ordering comparer rejects null; optional equality comparers use defaults |
| MultiMap flat-pair constructor | Default key and value equality | Same as omission |
| Priority queue | Inherit each policy from matching priority-queue input, otherwise default | Same as omission |

Use conversions when changing a value snapshot's storage and retaining policy. Use constructor comparer arguments when creating a domain deliberately.

Builder constructors with optional comparison policies also treat null as omission. Sequence builders inherit from `IValueSequence<T>`, set builders from `IValueSet<T>`, dictionary builders from `IValueDictionary<TKey,TValue>`, and ordered-dictionary builders from `IValueOrderedDictionary<TKey,TValue>`. Unsupported sources use defaults. Sorted builders also inherit ordering from `IValueSortedSet<T>` or `IValueSortedDictionary<TKey,TValue>` sources. Source-based specialized builders retain their source's policies. Without a source, optional equality policies use defaults.

Sorted storage requires a stable total ordering satisfying `Compare(x,y) == 0` exactly when equality says the values/keys are equal. Default string ordering is ordinal. Detected ordering-zero collisions with unequal values throw; comprehensive validation of arbitrary comparer code is not performed. Supply a compatible ordering explicitly when selecting non-default equality.

### Floating-point comparison

`FloatingPointComparers` provides reusable, typed equality policies for floating-point data:

| Policy | Element type |
|---|---|
| `Double` | `double` |
| `Single` | `float` |
| `NullableDouble` | `double?` |
| `NullableSingle` | `float?` |

Each property returns the same comparer instance. All NaN signs and payloads compare equal and receive the same hash. Positive and negative zero compare equal. Other values use the runtime's numeric equality and hash behavior. Nullable policies keep null distinct from every number and give it hash zero. Comparisons and per-element hashes take O(1) time. Hash values are process-local, as with collection hashes.

The constructor defaults remain those in the comparison-policy table. The explicit floating-point policy has a different comparer identity from `EqualityComparer<T>.Default`; use the same policy throughout a value domain. For floating-point fields inside an object, tuple, or application type, supply a conforming comparer for that complete type.

On .NET Framework, standard default floating-point hashing can distinguish NaN payloads that numeric equality considers equal. For such data, choose the explicit policy when first constructing the collection. A hash table already built with an inconsistent policy must be rebuilt with a conforming comparer before ownership transfer.

See the executable [floating-point recipe](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/examples/Recipes/Recipes.cs).

The ownership preconditions still apply. See [supported environments](compatibility.md) for the runtime checks.

## Set relations

Set relation methods use the receiver's `ElementComparer` to interpret the input as a set, including equivalent duplicate values. For example, a set containing `0, 1, 2` is a proper superset of the sequence `0, 0, 1`. This contract applies to immutable sets, their standard interface views, and mutable set builders. See [complexity and memory](complexity.md) for the temporary storage used by relation checks.

## List search and removal

`ValueCollectionExtensions.Contains(list, item)`, the one-argument `list.Contains(item)`, `list.IndexOf(item)`, and `list.Remove(item)` use the stored element comparer when the static type selects the value extensions. Builders use the same policy for `Contains`, `IndexOf`, and `Remove`.

Standard list members accepting `equalityComparer` follow the .NET contract: null means `EqualityComparer<T>.Default`. This applies to `IndexOf`, `LastIndexOf`, `Remove`, `Replace`, and element-based `RemoveRange`. Pass `list.ElementComparer` explicitly when desired. Calls through an `IEnumerable<T>` variable can select LINQ's default comparison; static type and overload selection matter.

Search comparison does not change the stored equality domain of the returned snapshot. `Replace` throws when no match exists. Element-based `RemoveRange` removes the first occurrence for each supplied item, rather than all matching occurrences.

## Lookup, absence, and errors

A missing input and an explicitly empty sequence are distinct. Passing `default(ImmutableArray<int>)` to the `ValueArray<int>` constructor or to `ToValueArray()`, with or without a comparer, throws `InvalidOperationException` during construction. If an omitted input is allowed, check `IsDefault` before converting it. `ImmutableArray<int>.Empty.ToValueArray()` returns a value with zero elements.

- Standard set `TryGetValue` and dictionary `TryGetKey` retrieve the stored representative. On failure the out value is the input representative, as required by those standard contracts. The current fallback scans in O(n).
- Dictionary `TryGetValue` returns false with a possibly null/default value on failure. Dictionary keys and priority values are non-null.
- Empty `Peek`, `Pop`, `Dequeue`, and deque removal throw `InvalidOperationException`. Try extensions return false and retain the original snapshot as the remainder.
- Priority queue Try removal has separate out parameters: `TryDequeue(out element, out priority, out remainder)`. Element/priority may be null/default on failure; inspect the Boolean before use.
- Bulk extension methods validate a null source/input even when the supplied range is empty.
- Dictionary `Add` accepts an existing key with an equal value as a no-op and rejects conflicting values. `SetItem` adds or replaces.

In an unordered dictionary with `StringComparer.OrdinalIgnoreCase` as its `ValueComparer`, the values `"A"` and `"a"` compare equal. If you assign `"a"` to a key that holds `"A"`, equality alone does not tell you which spelling you will read back after `SetItem`, `SetItems`, or a builder assignment. If casing matters for display or export, use `StringComparer.Ordinal` for values or keep the display spelling separately.

## Specialized domains

| Domain | Contract |
|---|---|
| Deque | Front-to-back order, edits at both ends, distinct from list/stack/queue |
| Ordered dictionary | Association and insertion position both participate in equality |
| MultiMap | Set-valued map; no empty groups; duplicate pairs collapse; `Count` counts keys, `PairCount` counts distinct pairs |
| Priority queue | Smallest priority first; FIFO ties; duplicate entries retained; enumeration follows dequeue order |

Ordered dictionaries implement `IImmutableDictionary<TKey,TValue>` directly and retain their own ordered equality contract. They do not implement the unordered `IValueDictionary<TKey,TValue>` domain. `Add` and `AddRange` append new keys in input order; an existing key with an equal value keeps its representative and position. `SetItem` and `SetItems` retain existing positions and append new keys; later supplied values win unless the value comparer considers them equal. `Remove` and `RemoveRange` preserve the relative order of surviving entries. Standard `Contains(pair)` uses both key and value comparison policies, and `TryGetKey` returns the stored key representative.

Deque, MultiMap, and priority queue expose their own immutable operations and read-only collection contracts because .NET has no corresponding immutable interfaces for those domains. MultiMap enumeration yields grouped `IValueSet<TValue>` values, while construction accepts flat key/value pairs. Every group is nonempty and uses the multimap's `ValueComparer` instance. The dedicated `IValueMultiMap` conversion preserves the original value type and both comparer policies.

`ValueMultiMapBuilder.Add` and `ValuePriorityQueueBuilder.Enqueue` reject a count increase beyond `Int32.MaxValue` with `OverflowException` before changing the collection contents. Adding an existing MultiMap pair remains a successful no-op at this limit.

Equivalent priorities share a FIFO bucket. Its first priority remains the representative until the bucket becomes empty, including after the first element is dequeued. Constructors, immutable updates, bulk updates, and builders use the same rule. `Peek` and enumeration return this representative, which can differ from the original spelling of an equivalent input priority. Enqueuing into a newly created bucket selects a new representative.

## Group order and multiplicity

Use Lookup to preserve order and duplicates per key, MultiMap for distinct values per key, or MultiSet to compare frequencies without grouping by a separate key.

```csharp
string[] items = ["A1", "B2", "A1"];
var groups = items.ToValueLookup(x => x[0]);
ReadOnlySpan<string> group = groups['A'].AsSpan(); // ["A1", "A1"]
IValueMultiSet<string> bag = items.ToValueMultiSet();
int copies = bag.CountOf("A1"); // 2
```

- `IValueLookup<TKey,T>` implements `ILookup<TKey,T>`. Key order is unspecified and ignored in equality. Null keys are supported. Missing keys return an empty list. Remove drops the first match and removes empty groups. RemoveKey drops the whole group.
- The concrete `ValueLookup` indexer returns a `ValueArray<T>`. `AsSpan()` views the current snapshot without copying. Elements are not deep-copied. Updates copy the affected group.
- For repeated appends, use `ValueLookupBuilder`. The first `Build()` copies all groups. The first subsequent append allocates storage to track changes. Later builds copy only changed groups and share the rest with the previous snapshot.
- `IValueMultiSet<T>` counts all occurrences in Count and equivalence classes in DistinctCount. Enumeration repeats each first representative by frequency in unspecified order. Remove drops one occurrence. Adding beyond Int32.MaxValue throws OverflowException.
- Both domains include comparer identity in equality. The first key spelling survives updates. Projection defaults to the target element type's default comparer. External implementations can delegate hashing to a built-in snapshot with matching policies.

## Synchronous and asynchronous access and bulk operations

```csharp
ValueArray<int> samples = [2, 3, 5];
IValueList<int> list = samples;
if (list.TryGetSpan(out var view))
    Console.WriteLine(view[0]); // 2
ReadOnlyMemory<int> memory = samples.UnsafeAsMemory();
var squares = list.SelectToValueArray(x => x * x); // [4, 9, 25]
```

TryGetSpan succeeds for ValueArray, including empty arrays. For tree lists and external implementations it returns false and an empty span without enumeration. Reacquire AsSpan after an await, or pass UnsafeAsMemory only to trusted read-only consumers. Neither path copies. **Mutating the array via MemoryMarshal or another alias can corrupt shared values, cached hashes and dictionary lookups.** Use ToArray to isolate a potentially mutating consumer.

SelectToValueArray projects once in order with the default or supplied destination comparer. ValueArray inputs allow exact sizing. Lookup and MultiSet builder AddRange calls retain the successfully added prefix if source enumeration fails.

## JSON round trips (.NET 10)

```csharp
var options = new System.Text.Json.JsonSerializerOptions()
    .AddValueLists<int>()
    .AddValueMultiSets<int>()
    .AddValueLookups<string, int>();
IValueLookup<string, int> lookup = new[] { 1, 1, 2 }.ToValueLookup(_ => "A");
string json = System.Text.Json.JsonSerializer.Serialize(lookup, options);
var copy = System.Text.Json.JsonSerializer.Deserialize<IValueLookup<string, int>>(json, options);
Console.WriteLine(lookup.Equals(copy)); // True
```

Register each type once before use. Lists and multisets use arrays. Lookup stores one pair per group, for example `[["A",[1,1,2]]]`. Empty groups and duplicate keys are rejected. IValueList reads as ValueArray. Writing with a different comparer instance than registered throws JsonException. Policies are not serialized. Configure matching policies at both ends because mismatches cannot always be detected. Keys and elements must themselves round-trip as equal values. For example, a byte[] with default reference equality reads back as a different object.

## Enumeration

Generic and nongeneric enumeration observe the same immutable snapshot. Sequence domains enumerate in their documented order; ordered dictionaries retain insertion order, and sorted representations use their ordering comparer. Unordered set/map enumeration has no shared order across representations. Independently obtained enumerators can traverse the same snapshot independently.

The public enumerator type depends on the representation. Read `Current` after `MoveNext` returns true and dispose the enumerator when supported; `Reset` and behavior outside a valid position depend on the underlying enumerator. Builder enumerators traverse mutable buffers and can be invalidated by edits. Build a snapshot when enumeration must remain stable during later builder changes.

The ordered dictionary and its builder expose their own struct enumerators. Before the first successful `MoveNext` and after enumeration ends, generic `Current` is the default pair and non-generic `Current` throws `InvalidOperationException`. `IEnumerator.Reset` returns to the initial position. Builder edits, including replacement of an existing value, invalidate subsequent `MoveNext` and `Reset` calls. An immutable snapshot's enumerator remains independent of later builder edits.

## Builders and external implementations

Nine builders cover lists, sets, dictionaries, ordered dictionaries, stacks, queues, deques, multimaps, and priority queues. List/set/dictionary builders offer storage enums. Every built snapshot remains unchanged after further builder edits; builders themselves require thread confinement. See [Build and memory costs](complexity.md).

List builder `AddRange`/`InsertRange`, dictionary builder `AddRange`/`SetItems`/`RemoveRange`, and set builder `UnionWith`/`IntersectWith`/`ExceptWith`/`SymmetricExceptWith` consume finite inputs before editing. They accept the builder itself and finite lazy projections of it. Input processing uses O(m) temporary storage. Iterators and comparison callbacks must not reenter and mutate the builder; batch operations do not promise rollback of all changes after an error while applying the buffered items.

`ToBuilder()` selects `Sorted` storage for sorted interface sources, including external implementations. A built-in `ValueSortedArrayDictionary` retains `SortedArray` storage.

| Builder | `Build()` return type |
|---|---|
| List / set / dictionary with selectable storage | `IValueList<T>` / `IValueSet<T>` / `IValueDictionary<TKey,TValue>` |
| Ordered dictionary | `ValueOrderedDictionary<TKey,TValue>` |
| Stack / queue / deque | `ValueStack<T>` / `ValueQueue<T>` / `ValueDeque<T>` |
| MultiMap | `ValueMultiMap<TKey,TValue>` |
| Priority queue | `ValuePriorityQueue<TElement,TPriority>` |

`Build()` preserves content and comparison policies; it does not promise distinct object identity or a deep copy of elements. Use value equality to compare results. List builders also offer `ToValueList()` and `ToValueArray()` when a concrete representation is required.

`ValueListBuilder`, `ValueSetBuilder`, and `ValueDictionaryBuilder` also provide `MoveToImmutable()`. It returns the same interface and selected representation as `Build()`, then leaves the builder empty with the same comparison policies. The builder can be reused immediately. All prior snapshots and the moved snapshot remain unchanged by later edits. Discard any views and enumerators obtained before moving and obtain fresh ones from the reset builder.

Hash storage transfers the builder's privately owned table without copying entries. Array storage uses an immutable-array builder: it transfers the buffer when count equals capacity, or copies the live elements when there is spare capacity. Other storage freezes or rebuilds as `Build()` does, then clears the builder. See the [transfer costs](complexity.md#ownership-transfer) before assuming that a move is constant-time for every representation.

External implementations must implement one semantic equality domain, override `object.Equals` and `GetHashCode`, and support equality with any conforming implementation of that domain. Preserve comparer identity and snapshot semantics through updates. `ValueEquality` provides common algorithms; its ordered helpers require callers to enforce the semantic domain. MultiMap and priority queue implementations can delegate equality/hashing to a canonical built-in snapshot with matching policies. Marker interfaces alone do not enforce these laws.

## Transfer external storage

These explicit ownership-transfer factories adopt a standard mutable collection in O(1) without copying its elements or entries:

| Factory | Accepted source | Comparison policies |
|---|---|---|
| `ValueArray<T>.UnsafeMoveFrom(ref source, comparer)` | `T[]` | Supplied element comparer, or default when omitted/null |
| `ValueHashSet<T>.UnsafeMoveFrom(ref source)` | `HashSet<T>` | Retains `source.Comparer` |
| `ValueHashDictionary<TKey,TValue>.UnsafeMoveFrom(ref source, valueComparer)` | `Dictionary<TKey,TValue>` | Retains `source.Comparer` for keys; supplied value comparer, or default when omitted/null |

On success, the source variable is replaced with an empty instance, preserving the source's comparer for hash sets and dictionaries. A null source throws `ArgumentNullException` naming `source`. Existing table capacity is retained by the returned snapshot; element objects are not deep-cloned. `List<T>` has no transfer factory; its normal conversion constructs independent snapshot storage.

See the executable [external transfer recipe](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/examples/Recipes/Recipes.cs).

**The caller must exclusively own the transferred storage.** After transfer, stop using every other alias, span, or memory view that can mutate it; an adopted array must not be returned to a pool. External modification would break snapshot immutability and could invalidate a cached hash code, including when the snapshot is a key in another collection. Resetting one `ref` variable does not establish this ownership, and neither C# nor VC001 verifies all aliases. Use the copying constructor when that precondition cannot be guaranteed. The library's own builder `MoveToImmutable()` manages this ownership internally.
