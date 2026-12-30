---
name: immutive-valuecollections
description: Use Immutive.ValueCollections in C# applications. Apply when selecting immutable collection storage, defining content equality and comparer policies, constructing with builders, interoperating with IImmutable interfaces, using multimaps or priority queues, or correcting VC001, VC002 or VC003 diagnostics.
---

# Use Immutive.ValueCollections

Use `Immutive.ValueCollections` as the namespace and package ID. Read the skill from the project's resolved package version. Select its `net10.0` or `netstandard2.0` asset through NuGet; check `docs/en/compatibility.md` in that package for the tested runtime and compiler matrix. Use constructors and arrays in C# 7.3 consumers, or collection expressions with C# 12-capable compilers. Use a Roslyn 4.8 or newer host for the bundled analyzer. Linux x64 Native AOT and trimming have been tested for published 1.0.0 representative consumers. Development CI also verifies Linux x64 and Windows x64 against each actual candidate package; consult the compatibility document for tested workloads and limits rather than claiming general compatibility.

## Choose the semantic domain first

- Use `IValueList<T>` for indexed, ordered values; choose `ValueArray<T>` for O(1) indexing with copying edits or `ValueList<T>` for O(log n) indexed edits.
- Use `IValueSet<T>` for unordered unique elements and `IValueDictionary<TKey,TValue>` for unordered key/value associations.
- Use `IValueSortedSet<T> : IValueSet<T>` or `IValueSortedDictionary<TKey,TValue> : IValueDictionary<TKey,TValue>` when sorted traversal must be part of the interface contract. Retain their unordered equality domain when comparing with hash storage.
- Choose `ValueSet` / `ValueDictionary` for persistent updates, `ValueHashSet` / `ValueHashDictionary` for hash lookup with copied snapshots, `ValueSortedSet` / `ValueSortedDictionary` for sorted traversal, and `ValueFrozenSet` / `ValueFrozenDictionary` for read-heavy snapshots.
- Choose `ValueSortedArrayDictionary` for compact sorted storage and binary-search lookup; budget O(n log n) for changed updates in the current implementation.
- Use `IValueOrderedDictionary` when insertion position is part of equality; keep it separate from the unordered `IValueDictionary` domain.
- Use `IValueStack`, `IValueQueue`, or `IValueDeque` for their distinct access and equality semantics.
- Use `IValueMultiMap<TKey,TValue>` for a map of sets: Count counts keys, PairCount counts distinct pairs.
- Use `IValuePriorityQueue<TElement,TPriority>` for minimum-priority removal with FIFO ties and preserved duplicates.

Consult the version-matched package's `docs/en/complexity.md` for detailed operation, hash, builder, and retained-snapshot costs. When using an installed copy of this skill, resolve that document from the package root rather than assuming a relative repository path.

## Preserve the equality policy

Compare interface-typed values with `Equals` or `object.Equals`. Use `ReferenceEquals` only for intentional identity checks. Resolve VC001 instead of suppressing it.

For tuples containing interface-typed collections, use `object.Equals(leftTuple, rightTuple)`. Tuple `==` and `!=` select an operator per element and can compare a collection by reference. VC001 checks these elements and statically visible boxing conversions; for intentional identity checks, compare the collection elements explicitly.

Require matching semantic domains and the same equality comparer instances. A list and a queue remain different values even when their enumerations match. Reuse custom comparer instances; do not infer equivalence from a few sample inputs.

Keep keys, elements, and comparers stable for equality and hashing. Do not persist cached hash codes. Collection immutability does not deep-freeze element objects.

Use `ToValue*` to change storage while retaining comparison policies. Specify only the policies intentionally changed. Constructor defaults differ across families; pass all comparers when deliberately selecting a policy. For sorted storage, require stable total ordering with ordering-zero exactly when equality holds. Read `OrderingComparer` to determine ascending traversal; reverse the comparer for descending natural order. Sorted conversions and builders inherit it from the sorted interfaces, including external implementations. Include priority ordering identity when reasoning about priority queue equality.

Required non-null comparer arguments reject null. Optional nullable comparers select the documented inherited or default policy when omitted or null. Pass `EqualityComparer<T>.Default` explicitly when switching to default equality.

For floating-point NaN data on .NET Framework, choose `FloatingPointComparers.Double`, `Single`, `NullableDouble`, or `NullableSingle` explicitly. Reuse the same policy for the entire value domain and for external BCL hash tables before ownership transfer. Default comparer identity remains distinct. For floating-point fields inside object/tuple/application types, provide a conforming comparer for the complete type. See the package API and compatibility documents.

## Construct and update

Use collection expressions for supported list/set/map/sequence targets and constructors for explicit policies. Retain each immutable update's returned snapshot. VC002 reports discarded library update calls (including its own update extensions and direct conditional calls) as an error by default. VC003 reports direct discarded results of library Build, ToValue conversions (including ToValueLookup and ToValueMultiSet), SelectToValueArray, collection factory methods and ToBuilder as errors. Retain the result or use an explicit discard only when intentional. VC001 is also an error by default. These rules do not analyze every call form.

VC002 also detects implicit immutable `Add` calls in collection initializers. In `new ValueList<int>(new[] { 1 }) { 2 }`, the initializer discards the snapshot containing `2`. Use `new ValueList<int>(new[] { 1, 2 })` or `ValueList<int> values = [1, 2];` to retain both items.

Keep an `IValueSortedSet` or `IValueSortedDictionary` variable when subsequent updates need a sorted return type. Base value and standard immutable interfaces preserve the sorted result at runtime. Use `IValueList` for positional edits; no `IValueSortedList` is provided. For the key/value behavior of .NET `SortedList<TKey,TValue>`, choose `IValueSortedDictionary` with `ValueSortedArrayDictionary`.

Use `ToBuilder()` or the appropriate `Value...Builder` for repeated edits. Select list/set/dictionary storage with `ValueListStorage`, `ValueSetStorage`, or `ValueDictionaryStorage`. Keep the builder on one thread and call `Build()` at snapshot boundaries. Previously built snapshots remain unchanged.

Use list/set/dictionary builder `MoveToImmutable()` when handing off the current contents and starting the builder empty again. Storage and comparer policies are retained. Hash storage transfers the owned table in O(1); Array storage transfers an exact-size buffer or copies live elements when capacity is larger than count. Other storage uses normal Build costs followed by Clear. Reacquire views/enumerators after moving.

`ValueArray<T>.UnsafeMoveFrom(ref T[])`, `ValueHashSet<T>.UnsafeMoveFrom(ref HashSet<T>)`, and `ValueHashDictionary<TKey,TValue>.UnsafeMoveFrom(ref Dictionary<TKey,TValue>)` adopt external storage without copying and reset the source variable to empty. Choose them only when exclusive ownership is established: no other alias, span, or memory view may modify the transferred storage, and an adopted array must not be returned to a pool. C# and VC001 do not prove this ownership. Normal constructors copy when ownership is uncertain. Hash-set/dictionary transfers retain the source comparer; array element and dictionary value comparers can be supplied explicitly.

Supply finite inputs to builder bulk operations. List range insertion/addition, dictionary bulk updates/removal, and mutating set algebra buffer inputs before editing, so self-input and lazy projections are supported; budget O(m) temporary input storage. Keep callbacks from reentering and mutating the builder.

Do not assume every builder is faster: stack Push/Pop already share nodes, while its builder Build reconstructs the snapshot. Hash/array/frozen Build copies or rebuilds storage. Measure the workload when performance decides the representation.

## Interoperate with .NET

Assign List, Set, Dictionary, OrderedDictionary, Stack, and Queue values to their corresponding `System.Collections.Immutable.IImmutable*` interfaces. Both dictionary domains support `IImmutableDictionary`; the ordered domain preserves insertion position and keeps its distinct value equality. Use an interface-typed variable for explicitly implemented members that the concrete class does not expose publicly. Implement all inherited members when defining an external value collection; the interfaces contain no default bodies. Use `IValueSet` or `IImmutableSet` for portable set contracts because `IReadOnlySet` is additional to the .NET 10 asset.

For standard list methods with an explicit equalityComparer parameter, null means `EqualityComparer<T>.Default`. Pass the stored `ElementComparer` to use it. One-argument value list Contains/IndexOf/Remove use the stored comparer; LINQ calls through IEnumerable may use default equality.

Read stored representatives through standard set TryGetValue or dictionary TryGetKey. Their current fallback is O(n); on failure their out value is the input representative.

## Handle specialized operations

Use `source.ToValueMultiMap()` on an IValueMultiMap to copy it; do not treat grouped enumeration as flat input.

Use `TryDequeue(out element, out priority, out remainder)` for priority queues and inspect the Boolean before consuming element or priority. Use two-out TryDequeue for ordinary queues. Empty Try removal returns the original remainder.

Read [recipes](references/recipes.md) for compilable dictionary, sorted-contract, multimap, and priority-queue examples.

## Verify the consumer

Build the consuming project with nullable analysis and its normal warnings enabled. Exercise content equality, comparer retention, unchanged previous snapshots, and empty Try behavior relevant to the change. Check that the actual package analyzer reports a deliberately incorrect interface reference comparison when diagnosing analyzer loading. Use the repository harness when changing the library itself.
