# Complexity and memory

[日本語](../ja/complexity.md)

This document specifies the current implementation's asymptotic costs. The storage choices below are established by the linked source files; the bounds are derived from those algorithms. They are not benchmark measurements. This page contains no measured throughput, allocation counts, or crossover sizes. The [benchmark guide](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/benchmarks/README.md) describes reproducible measurements and their interpretation.

## Cost model

- `n` is the current `Count`; for a multimap it is the number of keys.
- `m` is the number of input items in a construction or bulk operation, including duplicates.
- `p` is a multimap's `PairCount`; `g` is the size of one selected value set.
- `b` is the number of distinct priority buckets; `q` is the selected bucket's queue length.
- `u` is the number of unfrozen nodes visited when a native builder freezes a snapshot. It is bounded by the current tree size. `d` is the number of edited multimap groups.
- `c` is allocated buffer capacity. Tables use `c = O(n)`; builders and hash sets can retain larger capacity after removals. Enumeration or copying of a sparse hash table can scan allocated slots, so substitute `c` for `n` for that work.
- `log n` means `log(n + 1)` when the collection can be empty.

Equality, ordering, hashing, predicates, and ordinary input iteration are treated as constant-cost operations. Add their actual costs for strings, nested collections, custom comparers, slow input iterators, or source indexers. Elements are copied as values or references; their object graphs are not cloned. Space describes collection storage and temporary buffers, excluding element-owned memory and garbage-collector work.

For hash tables, **expected** bounds assume well-distributed hashes. An individual hash lookup can be `O(n)` with collisions. Rebuilding a table from `m` arbitrary inputs has a conservative `O(m²)` collision bound; same-comparer native copy paths can be faster. For persistent hash trees, write `H(n)` for lookup/update time: expected `O(log n)`, worst `O(n)`. A hash collision can require scanning a bucket even though the outer tree is balanced.

The following tables describe a real change. A duplicate add, absent removal, or equal replacement can return the original snapshot after lookup. `Count`, `IsEmpty` where available, and obtaining an empty snapshot with `Clear()` are `O(1)`. Holding the previous snapshot keeps its storage alive. Storage columns describe the resulting snapshot and storage added by an update; initial construction may additionally buffer `O(m)` inputs.

## Sequences

| Implementation and source | Materialize `m` inputs | Access / search | Single update | Storage and sharing |
| --- | --- | --- | --- | --- |
| [ValueArray](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueArray.cs) | `O(m)` | Index `O(1)`; value search `O(n)` | Add, insert, set, remove: `O(n)` | `O(n)` contiguous storage; a changed snapshot copies `O(n)` elements |
| [ValueList](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueList.cs) | `O(m)` with constant-time input indexing/iteration | Index `O(log n)`; value search `O(n)` | Add, insert, set, remove: `O(log n)` | `O(n)` tree nodes; `O(log n)` new path nodes per change |
| [ValueStack](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueStack.cs) | `O(m)`; compatible stack constructor shares in `O(1)` | Peek `O(1)`; value search `O(n)` | Push/pop `O(1)` | `O(n)` linked nodes; push allocates one node; pop returns the existing tail |
| [ValueQueue](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueQueue.cs) | `O(m)` | Peek `O(1)`; value search `O(n)` | Enqueue `O(1)`; dequeue amortized `O(1)` on one linear version path, worst `O(n)` | Two persistent stacks; enqueue adds `O(1)` storage; a rear-stack reversal adds up to `O(n)` nodes |
| [ValueDeque](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/SpecializedCollections.cs) | `O(m)` with constant-time input indexing/iteration | Both end peeks `O(log n)`; value search `O(n)` | Add/remove at either end `O(log n)` | Immutable list tree; `O(log n)` new path nodes per change |

Full enumeration is `O(n)` under the cost model. Array and stack traversal use constant auxiliary state; tree traversal needs up to `O(log n)` state. Queue enumeration can initialize a reversed rear-stack cache and allocate `O(n)` nodes. Priority-queue enumeration has the same behavior inside its FIFO buckets.

Queue amortization applies to advancing one version at a time. Branching from earlier snapshots can reverse shared rear stacks in separate queue instances, so it does not imply constant total work per edge across an arbitrary version tree. The BCL can reuse a reversal cached on the same queue instance. See the [queue implementation](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueQueue.cs) and the BCL evidence below.

The `ToValue*` conversion shortcuts may return the same compatible instance in `O(1)`. Do not infer the same shortcut for every constructor or an explicit comparer conversion; inspect the selected overload in [ValueCollectionExtensions](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueCollectionExtensions.cs) and [SpecializedExtensions](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/SpecializedBuilders.cs).

## Sets

| Implementation and source | Materialize `m` inputs | `Contains` | Single add/remove | Storage and sharing |
| --- | --- | --- | --- | --- |
| [ValueSet](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueSet.cs) | Expected `O(m log m)`; collision bound `O(m²)` | `H(n)` | `H(n)` | `O(n)` persistent hash-tree storage; `O(log n)` new tree/bucket path nodes per change |
| [ValueHashSet](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueHashSet.cs) | Expected `O(m)`; collision bound `O(m²)` | Expected `O(1)`, worst `O(n)` | Expected `O(n)` copy; hash rebuild/capacity qualifications apply | Private hash table; changed snapshot copies its table; capacity may exceed live count |
| [ValueSortedSet](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueSortedSet.cs) | `O(m log m)` | `O(log n)` | `O(log n)` | `O(n)` sorted-tree nodes; `O(log n)` new path nodes |
| [ValueFrozenSet](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueFrozenSet.cs) | Expected `O(m)`; collision bound `O(m²)` | Expected `O(1)`, worst `O(n)` | Rebuild: expected `O(n)`, collision bound `O(n²)` | `O(n)` frozen storage plus construction buffers; changed snapshots rebuild storage |

Frozen storage is a read-oriented representation. Its runtime-selected layout and construction work depend on the element type, comparer, and data. The asymptotic lookup bound does not establish a speed advantage over the ordinary hash representation.

Set algebra (`Union`, `Intersect`, `Except`, `SymmetricExcept`) consumes the supplied sequence. A safe expected upper bound for persistent hash or sorted output is `O((n + m) log(n + m))`; hash collisions can raise the hash work to `O((n + m)²)`. Hash/frozen output uses expected `O(n + m)` table work and `O(n + m)` temporary/output storage, with the same collision qualification.

`ValueSortedSet` relation methods such as `IsSubsetOf` first build a temporary `HashSet<T>` with the stored equality comparer. They therefore use expected `O(n + m)` time and up to `O(n + m)` temporary space, even though ordinary membership uses the sorted tree. Its bulk builder also buffers input or existing elements for some operations. These are different algorithms from value `Equals(IValueSet<T>)` below.

For selected built-in types with default ordering and equality, a nonempty sorted set compares arrays, plain `List<T>` instances and streams in order first. If the elements match in sequence, `SetEquals` needs only the traversal state. It identifies previously matched elements by rank for up to 32 probes. For a different order or many duplicates it can replay the matched prefix from the tree and use a temporary hash set without restarting the input. Other `ICollection<T>` inputs and custom policies use the hash set immediately. Expected time is `O(n + m)`. When default ordering and equality are known to agree, `Add` also avoids a second tree search.

For sufficiently large sets with default comparison policies for types such as integers and strings, `ValueSortedSet.Overlaps` checks a bounded prefix of the input against the tree. If the input ends or a match occurs within that prefix, the operation takes `O(k log n)` time for the `k` probes consumed and avoids copying the set. Longer searches and custom policies use a temporary hash table with expected `O(n + m)` time and `O(n)` extra space. The operation enumerates the input at most once and stops at the first match.

`ValueSet.IsProperSupersetOf` and the `PersistentHash` builder operation stream distinct input elements under `ElementComparer`. Let `r` be the number of distinct elements consumed from the `m` input items. With well-distributed hashes, the cost is expected `O(m + r log n)` time and `O(r)` temporary space; a conservative collision bound is `O(mr + rn)`. They enumerate the input at most once and do not copy the receiver's `n` elements. An element outside the receiver can end the comparison early. Other set representations retain the relation algorithms described above.

## Dictionaries

| Implementation and source | Materialize `m` inputs | Key lookup / positional access | Single add/set/remove | Storage and sharing |
| --- | --- | --- | --- | --- |
| [ValueDictionary](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueDictionary.cs) | Expected `O(m log m)`; collision bound `O(m²)` | `H(n)` | `H(n)` | `O(n)` persistent hash-tree storage; `O(log n)` new path nodes per change |
| [ValueHashDictionary](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueHashDictionary.cs) | Expected `O(m)`; collision bound `O(m²)` | Expected `O(1)`, worst `O(n)` | Expected `O(n)` copy; native copy paths can avoid rehashing | Private hash table; `O(n)` new table storage for a change |
| [ValueSortedDictionary](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueSortedDictionary.cs) | `O(m log m)` | `O(log n)` | `O(log n)` | `O(n)` sorted tree; `O(log n)` new path nodes |
| [ValueSortedArrayDictionary](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueSortedArrayDictionary.cs) | Expected `O(m log m)`; hash deduplication collision bound `O(m²)` | Key `O(log n)`; `GetAt` `O(1)` | `O(n log n)` upper bound | Two sorted arrays; `O(n)` new storage for a change |
| [ValueFrozenDictionary](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueFrozenDictionary.cs) | Expected `O(m)`; collision bound `O(m²)` | Expected `O(1)`, worst `O(n)` | Rebuild: expected `O(n)`, collision bound `O(n²)` | Frozen table plus temporary hash tables during construction/update |
| [ValueOrderedDictionary](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueOrderedDictionary.cs) | Expected `O(m)`; collision bound `O(m²)` | Key expected `O(1)`, worst `O(n)`; `GetAt` `O(1)` | Expected `O(n)` copy; insert/remove also shift positions | Ordered entry buffer and hash index; `O(n)` new storage for a change |

For `ValueSortedArrayDictionary`, `Clone()` calls the `SortedList(IDictionary, IComparer)` constructor, which copies and sorts the keys again. A changed update therefore has an `O(n log n)` upper bound even if the position shift itself is linear. Its constructor first deduplicates with a hash table, sorts once, and appends in sorted order. See [its implementation](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueSortedArrayDictionary.cs) and the BCL constructor evidence below.

Bulk dictionary operations in [ValueCollectionExtensions](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueCollectionExtensions.cs) use the native persistent operation or one builder for built-in representations. Hash/frozen storage therefore avoids a full snapshot copy for every input item: expected total table work is `O(n + m)`, followed by one snapshot build. Persistent hash work is bounded by `O(m H(n + m))` plus freezing; sorted-tree work by `O(m log(n + m))` plus freezing. Sorted-array output includes its final `O((n + m) log(n + m))` construction. Collision bounds and `RemoveRange`'s input-key buffer still apply. An external `IValueDictionary` falls back to repeated single operations, so its own update cost determines the total.

For supported built-in types such as integers and strings with default comparison policies, `ValueSortedDictionary` and `ValueSortedSet` skip a preliminary tree search during construction and insertion. `ValueSortedDictionary` and all five storage options of `ValueDictionaryBuilder` also skip the preliminary membership test in `TryGetValue`. Sorted strings use ordinal ordering. Custom keys and comparers keep the existing consistency checks.

Under the same conditions, the `SortedArray` builder relies on the tree to enforce unique keys. Its `Build()` skips the temporary hash table for duplicates and still allocates the output arrays. For a nonempty `ValueHashDictionary`, `SetItems` and `AddRange` reuse their private working copy as the result when the count and comparer identity stay the same. Copying the original dictionary and buffering the input still take expected `O(n + m)` time. When keys are added, a final copy avoids retaining excess capacity. Calling `Build()` on your own builder still isolates the snapshot from later edits.

`ValueOrderedDictionary.AddRange` and `SetItems` make one private copy per call and then edit it: expected `O(n + m)` time and up to `O(n + m)` resulting storage. They preserve existing positions and append new keys in input order. `RemoveRange` also copies once, but each successful removal shifts later entries. With `r <= min(n, m)` removed keys, its expected bound is `O(n + m + rn)`, with `O(n)` output storage. The inherited standard interface dispatches to these concrete bulk operations. External implementations supply their own bulk operations and complexity guarantees. Ordered and unordered value equality remain distinct domains.

Ordered storage uses a list of entries plus a key-to-position hash index. Middle insertion/removal moves entries and updates the affected positions. A builder edit is expected `O(n)`, and can take `O(n²)` with fully colliding keys. Construction/copy likewise has a collision bound of `O(n²)`. The public struct enumerator traverses the entry list with `O(1)` additional storage; enumeration through an interface may box it.

`ValueOrderedDictionary` and its builder use a known input count to reserve capacity without enumerating to obtain that count. Repeated pairs with equivalent keys and equal values under the selected comparison policies are accepted as one entry, so buffer capacity can remain `c = O(m)` even when final `n` is much smaller than `m`. Inputs without a non-enumerated count start with empty buffers and grow with the number of distinct keys. `ValueOrderedDictionaryBuilder.Build()` reserves capacity from the current `Count` and copies the current entries into an independent snapshot; the builder keeps its own buffer capacity. See the [capacity selection implementation](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/OrderedMap.cs). Snapshot copies duplicate the entry list and position index independently. Single insertions reserve one additional slot.

## Multiset

For `m` occurrences, `d` distinct classes and `r` classes occurring at least three times, [ValueMultiSet](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueMultiSet.cs) stores `O(d)` entries. `Create` and `ToValueMultiSet` read the input once. They count the first two occurrences of each class in the tree, then accumulate further occurrences in an `O(r)` temporary hash table and update the tree once per such class. This can cost extra space when many classes occur exactly three times. Expected construction time is `O(m + d log(d + 1))`, with a conservative `O(m²)` collision bound. A concrete snapshot with the same comparer is reused in `O(1)`.

`Count` and `DistinctCount` take `O(1)`. Membership, multiplicity, single updates and each builder addition take `H(d)`. The reusable builder updates the tree immediately, so a failed enumeration leaves the successfully counted prefix.

## Multimap and priority queue

Both implementations are in [SpecializedCollections](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/SpecializedCollections.cs).

| Implementation | Construction | Reads | Single update | Memory |
| --- | --- | --- | --- | --- |
| `ValueMultiMap<TKey,TValue>` | Expected `O(m log m)` upper bound; collision bound `O(m²)` | Key lookup `H(n)`; pair membership `H(n) + H(g)` | Add/remove pair `H(n) + H(g)`; remove whole key `H(n)` | `O(n + p)` outer/inner persistent trees; shares untouched groups and tree paths |
| `ValuePriorityQueue<TElement,TPriority>` | `O(m log(b + 1))`; a compatible concrete source can share in `O(1)` | Peek `O(log(b + 1))`; full enumeration `O(n + b)` | Enqueue `O(log(b + 1))`; dequeue amortized `O(log(b + 1))` on a linear path, worst `O(log(b + 1) + q)` | `O(n + b)` sorted priority tree and FIFO nodes; changed outer paths plus bucket queue updates/reversal |

The multimap constructor groups flat pairs, builds value sets, and freezes the outer dictionary. `Count` and `PairCount` are stored or directly available; reading either is `O(1)`. Removing a whole key does not enumerate that key's values. Converting an unchanged concrete multimap with `ToValueMultiMap()` returns it in `O(1)`; changing a comparer flattens the `p` pairs and constructs a new map.

A grouped `IValueMultiMap` source can share immutable value sets among keys. `PairCount` counts each distinct key/value association, so the logical pair count can be much larger than the number of physically retained value nodes. A builder and its snapshots preserve untouched shared groups; capacity checks use the logical pair count.

The priority queue uses a sorted dictionary of FIFO queues, not a binary heap. It locates the minimum bucket by starting a tree enumeration. Equal-priority entries retain FIFO order. Bucket queue reversals have the same linear-path/branching qualification as `ValueQueue`.

## Builders and snapshot cost

Builder implementations: [Builders.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/Builders.cs), [SpecializedBuilders.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/SpecializedBuilders.cs).

Native tree builders share a compatible immutable root when created. Edits can mutate private unfrozen nodes; paths shared with a prior snapshot must be copied. `Build()` freezes the unfrozen region in `O(u + 1)` time, up to `O(n)` for a wholly changed nonempty tree. A subsequent build without edits can reuse the frozen root in `O(1)`, although the value-collection wrapper may be new. This is not a constant-time guarantee for every build after edits.

If a history only needs one revision every 64 edits, keep a single `ValueListBuilder<T>` with `ValueListStorage.Persistent`, write each replacement through its indexer and call `ToValueList()` at each save point. Later edits leave saved revisions intact. For a small buffer with infrequent saves, copying an array at each save can allocate less. Compare the cost at your actual save interval.

| Builder / storage | Create from matching snapshot | Mutable operations | `Build()` |
| --- | --- | --- | --- |
| `ValueListBuilder`, `Persistent` | `O(1)` from `ValueList` | Index and single edits `O(log n)`; value search `O(n)` | Native freeze `O(u + 1)` |
| `ValueListBuilder`, `Array` | `O(n)` copy | Index/set `O(1)`; append amortized `O(1)`; middle insert/remove `O(n)` | `O(n)` copy on every build |
| `ValueSetBuilder`, `PersistentHash` | `O(1)` with identical comparer | `H(n)` membership/add/remove | Native freeze `O(u + 1)` |
| `ValueSetBuilder`, `Sorted` | `O(1)` with matching policies | `O(log n)` membership/add/remove | Native freeze `O(u + 1)` |
| `ValueSetBuilder`, `Hash` / `Frozen` | Expected `O(n)` materialization | Expected `O(1)` membership/add/remove; growth or collisions can be linear | Hash copy or frozen rebuild; expected `O(n)` every time |
| `ValueDictionaryBuilder`, `PersistentHash` / `Sorted` | `O(1)` with matching storage and policies | `H(n)` / `O(log n)` key operations | Native freeze `O(u + 1)` |
| `ValueDictionaryBuilder`, `Hash` / `Frozen` | Expected `O(n)` copy/materialization | Expected `O(1)` key operations; growth or collisions can be linear | Hash copy or frozen rebuild; expected `O(n)` every time |
| `ValueDictionaryBuilder`, `SortedArray` | `O(n log n)` from a sorted-array snapshot | Uses a mutable sorted-tree builder: `O(log n)` key operations | Traverse the tree in order and append without sorting again. `O(n log n)` for known comparison policies. Other policies also validate key equality, with expected `O(n log n)` and an `O(n²)` hash collision bound |
| `ValueOrderedDictionaryBuilder` | Expected `O(n)` | Key lookup/add/set expected `O(1)`; middle insert/remove `O(n)` | Expected `O(n)` full construction |
| `ValueStackBuilder` | `O(n)` buffer/reversal | Peek/pop `O(1)`; push amortized `O(1)`, growth `O(n)` | **`O(n)`**: copies to a temporary array and creates persistent stack nodes |
| `ValueQueueBuilder` | `O(n)` copy | Peek/dequeue `O(1)`; enqueue amortized `O(1)`, growth `O(n)` | `O(n)` persistent queue construction |
| `ValueDequeBuilder` | `O(1)` from `ValueDeque` | End insert/remove `O(log n)` | Native freeze `O(u + 1)` |
| `ValueMultiMapBuilder` | `O(1)` from `ValueMultiMap` | First touch of a group adds outer lookup; inner operations use `H(g)`; tracks edited groups | Freezes edited groups and updates the outer tree; see below |
| `ValuePriorityQueueBuilder` | `O(1)` from `ValuePriorityQueue` | Outer operations `O(log(b + 1))`; FIFO dequeue may reverse `q` nodes | Freezes outer-tree nodes; existing FIFO snapshots are reused |

Creating a builder from another representation or different comparer may enumerate and rebuild the source. Hash/frozen/ordered builder rows have the same hash-collision qualifications as their constructors. Mutable buffer capacity can outlive removed items. Snapshot `Build()` does not invalidate the builder, and later edits preserve all previous snapshots.

Array list builders use `ImmutableArray<T>.Builder`, reserve a known input count without enumerating to discover it, and copy once from a `ValueArray<T>` source. `Build()` and `ToValueArray()` copy the live elements into an independent array. Array-builder `RemoveAll` compacts the live elements in one pass using `O(n)` time and `O(1)` temporary storage; range and predicate removal clear the vacated reference slots without shrinking capacity. Hash/frozen set builders copy a compatible `ValueHashSet<T>` through the native table-copy path, avoiding per-element insertion when that path applies.

List builder `AddRange`/`InsertRange`, dictionary builder `AddRange`/`SetItems`/`RemoveRange`, and all four mutating set-algebra methods buffer their finite input before editing. This accepts self-input and lazy projections without changing their source mid-enumeration. Each call adds O(m) input-processing time and temporary storage to the storage-specific edit cost. Sorted set intersection/difference can additionally allocate their membership tables or current-element buffers. Immutable bulk operations that use these builders incur the same input-buffer cost.

For `ValueMultiMapBuilder`, let `d` be the edited groups. A build includes inner freezing, roughly `d` outer-tree updates, and outer freezing. Replacing an existing group can also invoke value-set equality when the old and new groups have equal counts. Thus the cost is `O(1 + u + d H(n + d))` **plus those group equality costs**, not simply `O(d)` or the number of added pairs. Empty groups touched by unsuccessful removals can also remain in the edit table until the next build.

## Ownership transfer

`UnsafeMoveFrom(ref source)` on `ValueArray<T>`, `ValueHashSet<T>`, and `ValueHashDictionary<TKey,TValue>` takes **O(1) time and additional storage**. It keeps the existing array/table, allocates a value wrapper and an empty replacement as needed, and assigns the replacement to the source variable. It does not enumerate, hash, compare, compact, or copy the entries. Retained storage is the source's full allocated capacity `c`, which can be much larger than the live count. Enumeration and copying of an adopted sparse hash table can scan slots left by earlier removals, so use the `O(c)` bound instead of assuming `O(n)` from the current count. These factories require [exclusive ownership of the source](api.md#transfer-external-storage).

`MoveToImmutable()` on list/set/dictionary builders returns the selected immutable representation and resets the builder to empty with the same comparison policies:

| Builder storage | Time and additional storage | Returned storage |
|---|---|---|
| List `Array`, count equals capacity | `O(1)` transfer and wrapper | Existing exact-size buffer |
| List `Array`, spare capacity | `O(n)` copy and new array | Exact-size copy; old buffer released by builder |
| Set / Dictionary `Hash` | `O(1)` transfer, wrapper and empty replacement | Existing table, including spare capacity |
| Persistent hash / list / sorted tree | `Build()` cost, then `O(1)` root clear | Frozen tree and its shared regions |
| Dictionary `SortedArray` | `Build()` cost, then `O(1)` tree clear | Newly constructed sorted arrays |
| Set / Dictionary `Frozen` | `Build()` cost plus clearing the mutable table, up to `O(c)` | Newly constructed frozen storage |

The list array path uses the BCL's `DrainToImmutable()`, so spare capacity causes a documented copy rather than a capacity-mismatch exception. A move does not copy or deep-clone element objects. All previously built snapshots remain valid, and subsequent edits use the reset builder's independent storage. The original construction of an external array/table and the construction of a builder are separate costs; include them when comparing complete construction workflows.

## Standard interfaces and list fallbacks

The standard bridges are in [Interfaces.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/Interfaces.cs), [ImmutableLookupOperations.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ImmutableLookupOperations.cs), and [ImmutableListOperations.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ImmutableListOperations.cs).

| API | Current algorithm and cost |
| --- | --- |
| Standard set `TryGetValue` | Scans stored elements to return the actual representative: `O(n)`, including hash/frozen sets |
| Standard dictionary `TryGetKey` | Scans keys to return the actual representative: `O(n)`, including hash/frozen and insertion-ordered dictionaries |
| Value-sequence `Contains` and one-argument value-list `IndexOf` | Linear search with stored `ElementComparer`: `O(n)` |
| Standard list `IndexOf` / `LastIndexOf` with range/comparer | Traverses from the beginning through the requested range; worst `O(n)`, not guaranteed `O(count)` for a small range near the end |
| Standard list `Remove(value, comparer)` / `Replace` | Linear search plus one representation-specific remove/set |
| Standard list `RemoveAll` | Buffers surviving elements, then rebuilds if changed: `O(n)` time and temporary space for built-in lists |
| Standard list `RemoveRange(items, comparer)` | Copies to `List<T>`, finds/removes one match per input, then rebuilds: `O(nm + n)` time, `O(n)` temporary space |

The stored comparer used by value-sequence conveniences does not change the standard list comparer contract: a `null` standard-operation comparer means `EqualityComparer<T>.Default`.

`AddRange`, `InsertRange`, and indexed `RemoveRange` dispatch to native operations for `ValueArray` and `ValueList`. Arrays copy once: adding/inserting `m` items costs `O(n + m)`; removing an index range costs `O(n)`. Tree add/insert builds a range subtree and rebalances; a conservative upper bound is `O((m + 1) log(n + m + 1))` with constant-time input indexing. Indexed removal of `m` elements performs repeated native removals, bounded by `O(m log n)`. These operations share unchanged tree regions. For an external `IValueList`, the fallback performs the corresponding single update once per input/removed element; its implementation determines the total time and allocation cost.

## Equality and hashing

Algorithms: [ValueEquality.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueEquality.cs), [HashCache.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/HashCache.cs), and [SpecializedCollections.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/SpecializedCollections.cs).

Comparer reference identity and semantic domain checks take constant time. Count or policy mismatches can reject equality immediately. Reference/compatible backing-storage shortcuts exist in several implementations; a general pair of distinct snapshots still has the following costs.

| Equality domain | Cost after metadata checks |
| --- | --- |
| List/array, stack, queue, deque | `O(n)` ordered comparison; stacks can stop at a shared tail |
| Unordered sets | Enumerate the left side and call `Contains` on the **right**: `O(n L_right(n))` |
| Unordered dictionaries | Enumerate the left side and call `TryGetValue` on the **right**: `O(n L_right(n))`, plus value comparisons |
| Insertion-ordered dictionary | `O(n)` pairwise ordered comparison |
| Multimap | Outer right-hand key lookups plus equality of corresponding value sets: expected up to `O(n log n + p log p)` for built-in persistent storage; collision bound `O(n² + p²)` |
| Priority queue | `O(n + b)` ordered element/priority comparison |

`L_right` is the lookup cost of the right operand. Consequently, equal set/dictionary contents can compare in expected `O(n)` when the right operand is hash/frozen storage, or `O(n log n)` when it is a persistent hash tree or sorted storage. Same concrete sorted storage with identical ordering comparer instances compares entries in sorted order in `O(n)` time; different ordering comparers and cross-representation comparisons retain the lookup-based path. Collision-heavy hash lookups can make comparison quadratic. Equality's truth value remains symmetric; implementation costs need not be. An external interface implementation contributes its own enumeration and lookup cost.

The first instance `GetHashCode()` is `O(n)` for ordinary collections, `O(n + p)` for a multimap, and `O(n + b)` for a priority queue. It enumerates contents; a multimap can reuse hashes already cached on its nested sets. The completed hash is cached per snapshot, making later calls `O(1)`. Concurrent first calls may duplicate computation. Hashing can initialize queue reversal caches, so a first hash is not universally allocation-free. A new snapshot is not promised an incrementally updated hash.

The public `ValueEquality.*Hash` helpers recompute their result on every call. A cached hash does not turn general equality into a constant-time operation. Hashes are process-local and require stable element/comparer behavior; they are not persistent identifiers.

## Choosing what to measure

The following are deductions from the cost model, not measured rankings or size thresholds.

| Workload | Useful comparison |
| --- | --- |
| Construct once, then mostly read | Compare direct construction with input-initialized builders, and compare array/hash/frozen lookup plus steady-state storage. Frozen's read-oriented layout does not remove its construction cost. |
| Many edits, one resulting snapshot | Compare a builder with repeated immutable updates, including builder creation and the final build. A copied-table builder can avoid one whole-table copy per edit; a direct constructor can still be cheaper for already-available input. |
| Frequent snapshots or retained earlier versions | Compare persistent trees with copied arrays/tables and measure the versions that remain reachable. Freezing after every edit still requires copying paths shared with earlier tree snapshots. |
| Repeated equality or dictionary-key use of a collection | Measure independent equal snapshots and actual first/cached instance hashes separately. Cached hashing does not cache general equality. |

For `k` retained, changed snapshots of approximately fixed positive size `n`, a persistent tree with path copying can use `O(n + k log n)` collection storage, while full array/table copies can require `O(kn)` under the capacity assumptions above. These describe reachable storage, not all bytes allocated during the edits or peak working memory. Element-owned objects are still shared references unless the application replaces them. The [retention experiment](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/benchmarks/README.md#first-use-and-memory) reports managed-heap estimates separately from BenchmarkDotNet's per-operation allocation counts.

## BCL evidence

These short source excerpts identify delegated behavior; the bounds above are derived together with the repository implementation.

- [ImmutableQueue source](https://source.dot.net/System.Collections.Immutable/System/Collections/Immutable/ImmutableQueue_1.cs.html): `_backwardsReversed ??= _backwards.Reverse();` establishes the per-instance reversal cache. Its [enumerator](https://source.dot.net/System.Collections.Immutable/System/Collections/Immutable/ImmutableQueue_1.Enumerator.cs.html) accesses `BackwardsReversed`.
- [SortedList constructor documentation](https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.sortedlist-2.-ctor?view=net-10.0) describes copied keys as “sorted once” and the constructor as an “O(`n` log `n`) operation.”
- [ImmutableHashSet bucket source](https://source.dot.net/System.Collections.Immutable/System/Collections/Immutable/ImmutableHashSet_1.HashBucket.cs.html) uses `_additionalElements.IndexOf(value, valueComparer)`; [ImmutableDictionary bucket source](https://source.dot.net/System.Collections.Immutable/System/Collections/Immutable/ImmutableDictionary_2.HashBucket.cs.html) likewise searches collision entries.
- [ImmutableList source](https://source.dot.net/System.Collections.Immutable/System/Collections/Immutable/ImmutableList_1.cs.html) implements indexed range removal with `result = result.RemoveAt(index);` in a loop. The [node implementation](https://source.dot.net/System.Collections.Immutable/System/Collections/Immutable/ImmutableList_1.Node.cs.html) supplies balanced range construction and freezing.
