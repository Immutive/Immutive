# Compare

`Compare` matches two snapshots and reports which fields changed. The schema determines which fields to compare.

## Compare the whole list {#compare}

Use [the original inputs](../concepts/#inputs). In `after`, the X coordinates are 15 for A and 25 for B. The generated `Data.StructureSchema` uses `Item.Id` to match A with A and B with B.

{{code:basicBoth}}

The returned [`StructureComparison`](../api/structurecomparison/) contains the two trees, `diff.Before` and `diff.After`, and the sequence of changes, `diff.Changes`. Use `diff.HasChanges` when you only need to know whether anything changed.

The [full comparison](../?file=compare#demo) reports two changes to `Position.X`. Each change has a `Path` identifying the item and field. Its `Before` and `After` nodes hold the old and new values.

| ID | Position.X before | Position.X after |
|---|---:|---:|
| A | 10 | 15 |
| B | 20 | 25 |

## Compare only the X coordinate of A {#select}

Replace the comparison above with this code. `ByKey("A")` identifies the item, and `Select` creates a schema restricted to its `Position.X`.

{{code:basicA}}

Try [A only](../?scope=a&file=compare#demo). The result contains **one change, A from 10 to 15**. B also changed, but it falls outside this comparison.

Now select **B only** and check **Keep B unchanged**. The selection has zero changes while the full list still has one, the change to A. To see all changes, compare with the original schema.

If both changes must remain in the count, [hide A in one display](../display/#visibility) instead. `ForDisplay` cannot recover a field already omitted by `Select`.

## Understand each kind of change {#changes}

Check [`change.Kind`](../api/structurechange/#member-kind) before using either node. A whole branch can be one change, even if a [report expands its children](../display/#tables).

| Kind | Example | Inspect |
|---|---|---|
| `Added` | Add C | `After` and, in an ordered list, `AfterIndex`. `Before` is null. |
| `Removed` | Remove B | `Before` and, in an ordered list, `BeforeIndex`. `After` is null. |
| `Modified` | Increase A.X | Both nodes. Check the node kind before reading a scalar. A group boundary or collection policy can change too. |
| `Reordered` | Reverse A and B | `BeforeOrder` is A, B and `AfterOrder` is B, A. Both nodes are null. `Path` identifies the list. |

Reordering compares the relative order of keys retained on both sides. Inserting C at the front alone leaves A and B in their old relative order. Ordinary maps and sets ignore enumeration order. An `OrderedDictionary` also compares retained-key order. For collection-level changes, [`PolicyChanges`](../api/structurecollectionpolicychange/) distinguishes a change of collection kind, key equality, value equality or ordering. [Collection tests]({{github}}/tests/ChangeReuse/CollectionSemantics.cs)

## Match rows and filter across revisions {#matching}

Choose a [key or a slot](../selection/#keys) first. If an existing schema uses positions, [`WithKey`](../api/structureschema-1/#member-withkey) can add a key to a top-level, non-recursive object list before composition or selection. Get the repeat again from the new schema. For nested lists, declare the key when defining the list.

Now keep points where **X is below 15**. A moves from 10 to 15. Should the comparison report a removal?

{{code:coreThreshold}}

`original.Values` contains 10 and `revised.Values` is empty. A still exists. A comparison includes both sides when **either side** meets the condition, so `diff.Changes` has one `Modified` from 10 to 15. `diff.After` contains 15. [Run this check](../core/#start).

Use `Where` for typed predicates and `WhereDisplayValue` for searching formatted text. Changing language or rounding can affect the latter. Both contain functions. `SaveSelection` throws `NotSupportedException` for these requests. Store the search terms separately.

## Separate row matching from value equality {#equality}

Change the spelling of A's ID to `a`. Leave all coordinates and B unchanged. The [generated schema](../concepts/#model) treats the new spelling as a different key. Try ignoring case when matching rows, then also when comparing their ID text.

{{code:coreMatch}}

| Schema | Same row? | Result |
|---|---|---|
| `Data.StructureSchema` | No | Remove A and add a |
| `relaxed` | Yes | One `Modified` for `Id` |
| `folded` | Yes | `HasChanges` is false |

`KeyMember` picks a direct key in a reflection schema. Use `KeyBy` for a calculated key. [`WithComparer`](../api/structureschema-1/#member-withcomparer) controls a field after matching. Equal keys must have equal hashes. With case-insensitive matching, A and a in **one input list** are duplicates. Use stable policy IDs when [saving settings](../selection/#contracts).

For a custom value with a [status](../selection/#states), [`WithVariant`](../api/structureschema-1/#member-withvariant) can extract an ordinary amount while retaining the original object. `WithVariantComparer` and `WithVariantFormat` accept separate rules for ordinary values and other states. A missing price displayed as zero can still differ from a known zero. [Example with a custom price type]({{github}}/tests/TypedPricing/StatefulPrices.cs)

## Reuse results deliberately {#reuse}

A call to `Read` or `Compare` starts a new evaluation. Keep both snapshots unchanged until you finish using the result. Reuse the comparison for several [displays](../display/).

To share a baseline, pass standalone `Read` results from the **same schema instance** to [`CompareTrees`](../api/structureschema-1/#member-comparetrees), as in the threshold example. A new `Select` or `RestoreSelection` creates a different instance. Passing its tree or a previous comparison's `After` tree raises `ArgumentException`. A comparison side can already reflect the other side's predicate. For incompatible inputs, first [convert them to common units and types]({{github}}/tests/ChangeReuse/CommonOrder.cs).

[Measure evaluation and memory](../performance/) · [Verify reuse and failures]({{github}}/tests/ChangeReuse/TreeReuse.cs)
