# API contracts

[日本語](../ja/api.md) · [README](../../README.md) · [Complexity](complexity.md)

## Standard immutable interfaces

| Value contract | Standard contract | Value domain |
|---|---|---|
| `IValueList<T>` | `IImmutableList<T>` | Ordered elements |
| `IValueSet<T>` | `IImmutableSet<T>` and `IReadOnlySet<T>` | Unordered distinct elements |
| `IValueDictionary<TKey,TValue>` | `IImmutableDictionary<TKey,TValue>` | Unordered associations |
| `IValueStack<T>` | `IImmutableStack<T>` | Top-to-bottom elements |
| `IValueQueue<T>` | `IImmutableQueue<T>` | Dequeue-order elements |

Each value contract also exposes its domain-specific `IEquatable<IValue...>` contract. Update members on value interfaces return the value interface; invoking the standard interface returns the standard interface with the same immutable value implementation behind it.

Default interface methods supply standard operations and bridges. In C#, default interface members are accessed through the interface; a concrete class need not expose a corresponding public instance method. Use an `IValueList<T>` / `IImmutableList<T>` variable for the complete standard surface.

The `IValueCollection<T>` and `IValueSequence<T>` markers do not define cross-domain equality. All built-in snapshots are reference types: `default` is null, and `Empty` is a non-null empty value.

## Equality and hashing

- Values must belong to the same closed semantic domain. Lists compare across array/tree storage, and sets/maps compare across their storage implementations.
- Equal values use the identical equality comparer instances (`ReferenceEquals`), including independent key/value comparers for maps. Distinct custom comparer objects are distinct domains even if sample comparisons agree.
- List, stack, queue, deque, and ordered-map equality includes order. Set and ordinary dictionary equality does not.
- Sorted set/map ordering changes representation and enumeration order, but not value identity. Priority queue ordering identity participates in equality because it determines observable dequeue behavior.
- `object.Equals`, typed `Equals`, and `GetHashCode` agree for conforming implementations. Equal contents do not imply equal values across different domains or comparer identities.
- Collection hash codes are cached and process-local. Do not persist them or use them as cryptographic digests.
- Elements, keys, and comparers must remain stable for equality and hashing. Snapshot construction does not deep-clone element objects. Comparers must be immutable, thread-safe, satisfy equality/hash laws, and treat null only as equal to null with hash zero.

Use `Equals` for interface-typed values. Same-concrete-type `==` operators implement value equality. Built-in reference comparisons through interfaces, object, or generic constraints may bypass those operators; VC001 detects statically identifiable cases. It cannot recover provenance after a value has been stored in an untyped object variable or through dynamic dispatch.

## Comparison policies

`ToValue*` conversions preserve comparer instances from supported value sources. Specifying one comparer overrides only that policy; unspecified policies remain inherited. Changing equality may collapse entries; conflicting values for the same resulting dictionary key throw.

Constructor defaults are explicit:

| Constructor family | Omitted equality policy |
|---|---|
| List, array, stack, queue, deque | Inherit from an `IValueSequence<T>` input, otherwise default |
| Set and dictionary representations; ordered dictionary | Default; pass comparers explicitly to select another domain |
| MultiMap flat-pair constructor | Default key and value comparers |
| Priority queue | Inherit from matching priority-queue input, otherwise default |

Use conversions when changing a value snapshot's storage and retaining policy. Use constructor comparer arguments when creating a domain deliberately.

Sorted storage requires a total ordering satisfying `Compare(x,y) == 0` exactly when equality says the values/keys are equal. Default string ordering is ordinal. Detected ordering-zero collisions with unequal values throw; comprehensive validation of arbitrary comparer code is not performed. Supply a compatible ordering explicitly when selecting non-default equality.

## List search and removal

`ValueCollectionExtensions.Contains(list, item)`, the one-argument `list.Contains(item)`, `list.IndexOf(item)`, and `list.Remove(item)` use the stored element comparer when the static type selects the value extensions. Builders use the same policy for `Contains`, `IndexOf`, and `Remove`.

Standard list members accepting `equalityComparer` follow the .NET contract: null means `EqualityComparer<T>.Default`. This applies to `IndexOf`, `LastIndexOf`, `Remove`, `Replace`, and element-based `RemoveRange`. Pass `list.ElementComparer` explicitly when desired. Calls through an `IEnumerable<T>` variable can select LINQ's default comparison; static type and overload selection matter.

Search comparison does not change the stored equality domain of the returned snapshot. `Replace` throws when no match exists. Element-based `RemoveRange` removes the first occurrence for each supplied item, rather than all matching occurrences.

## Lookup, absence, and errors

- Standard set `TryGetValue` and dictionary `TryGetKey` retrieve the stored representative. On failure the out value is the input representative, as required by those standard contracts. The current fallback scans in O(n).
- Dictionary `TryGetValue` returns false with a possibly null/default value on failure. Dictionary keys and priority values are non-null.
- Empty `Peek`, `Pop`, `Dequeue`, and deque removal throw `InvalidOperationException`. Try extensions return false and retain the original snapshot as the remainder.
- Priority queue Try removal has separate out parameters: `TryDequeue(out element, out priority, out remainder)`. Element/priority may be null/default on failure; inspect the Boolean before use.
- Bulk extension methods validate a null source/input even when the supplied range is empty.
- Dictionary `Add` accepts an existing key with an equal value as a no-op and rejects conflicting values. `SetItem` adds or replaces.

## Specialized domains

| Domain | Contract |
|---|---|
| Deque | Front-to-back order, edits at both ends, distinct from list/stack/queue |
| Ordered dictionary | Association and insertion position both participate in equality |
| MultiMap | Set-valued map; no empty groups; duplicate pairs collapse; `Count` counts keys, `PairCount` counts distinct pairs |
| Priority queue | Smallest priority first; FIFO ties; duplicate entries retained; enumeration follows dequeue order |

These interfaces currently expose their domain-specific immutable operations and read-only collection contracts. They do not inherit an unrelated standard immutable domain. MultiMap enumeration yields grouped `IValueSet<TValue>` values, while construction accepts flat key/value pairs. The dedicated `IValueMultiMap` conversion preserves the original value type and both comparer policies.

Equivalent priorities share a FIFO bucket. `Peek` and enumeration return the bucket's representative priority, which can differ from the original spelling of an equivalent input priority.

## Builders and external implementations

Nine builders cover lists, sets, dictionaries, ordered dictionaries, stacks, queues, deques, multimaps, and priority queues. List/set/dictionary builders offer storage enums. Every built snapshot remains unchanged after further builder edits; builders themselves require thread confinement. See [Build and memory costs](complexity.md).

External implementations must implement one semantic equality domain, override `object.Equals` and `GetHashCode`, and support equality with any conforming implementation of that domain. Preserve comparer identity and snapshot semantics through updates. `ValueEquality` provides common algorithms; its ordered helpers require callers to enforce the semantic domain. MultiMap and priority queue implementations can delegate equality/hashing to a canonical built-in snapshot with matching policies. Marker interfaces alone do not enforce these laws.
